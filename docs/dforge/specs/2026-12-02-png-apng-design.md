# PNG and APNG — design

**Written 2026-12-02.** M2 epic #2 of the portable media stack
(`docs/dforge/specs/2026-11-24-portable-media-stack-design.md`: R17 PNG and APNG decode and encode, every bit depth,
colour type and interlace; R2 untrusted input, R3 fuzz, R4 speed, R5 conformance, R6 ported code, R7 documentation).
darkraise-framework at `a175666ee` (`auto/jpeg-codec`, before its merge into `master`).

**Execution strategy:** sequential — inline execution

**Depth:** full — risk,interface,approach

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-12-02).

1. **Process.** "Full dforge flow (Recommended)".
2. **JPEG branch.** Asked how `auto/jpeg-codec`, finished but unmerged and the owner of shared code this epic consumes
   (`DecodeLimits.MaxMetadataBytes`, `ImageInfo.Warnings`), reaches `master`. Answer: **"You merge it locally"**: the
   merge gates run on it and it is merged into local `master` in the primary checkout, no push; this epic's branch is
   cut from that `master`.
3. **Frame model (the approach).** Asked what decoding frame N of an APNG (and later GIF and animated WebP, which reuse
   the API) returns: the composited canvas, the raw stored sub-frame (the caller composites), or both. Answer:
   **"Composited canvas (Recommended)"**: frame N is the full canvas as a viewer shows it, disposal and blending
   applied; `ImageInfo` gains the loop count and per-frame delays; a one-pass entry point streams every composited frame
   (§2.2).
4. **Encoder colour type and depth.** Asked: lossless automatic reduction with overrides, explicit only, or automatic
   with lossy quantization. Answer: **"Lossless auto + overrides (Recommended)"**: by default the smallest exact form;
   `PngEncoderOptions` can force colour type, bit depth and interlace, and a forced form that cannot hold the pixels
   exactly throws (§5).
5. **Metadata.** Asked: ICC, EXIF and XMP; plus IPTC through a raw-profile text chunk; plus colour chunks reported on
   `ImageInfo`. Answer: **"ICC, EXIF, XMP (Recommended)"**: decode keeps iCCP, eXIf and the XMP iTXt chunk as today,
   encode writes them; IPTC and the colour chunks (sRGB, gAMA, cHRM, cICP) stay with the Image metadata (R34) and
   Resampling and colour (R31, R32) epics.

Rulings made while writing, not asked (the critic and Fable check them):

6. **APNG reference.** libpng 1.6.48 (the version of `conformance/png`) with `libpng-1.6.48-apng.patch` (the APNG
   project's patch for that release, SourceForge `apng/files/libpng/libpng16`, dated 2025-05-04), built from source
   like JPEG's reference. The three pins (the libpng 1.6.48 archive, the patch and the `apngdis` 2.9 source, each with
   `url`, `sha256`, `licence` and an optional `mirror`) live under `sources` in `conformance/png-apng/source.json`, as the
   JPEG corpora pin theirs, because `ci.yml:153` refuses a `references=` dispatch without that file;
   `conformance/png-encode/source.json` pins the same libpng build. The patch reads frames; compositing is done by
   `tools/conformance/apng_reference.c` following the APNG rules of the PNG Third Edition (W3C Recommendation, 2025)
   with the integer blend of `apngdis` 2.9 (§3 Compositing). Because that compositor is ours, each oracle's coverage
   is stated: the `apngdis` 2.9 binary itself (zlib licence, built from its pinned source, with its own reader,
   region and disposal handling, independent of `apng_reference.c`) is the cross-check for every case of 8 bits or
   less, which it expands to RGBA8 without loss, and for every 16-bit case whose frames use `SOURCE`, or `OVER` with
   source alpha only 0 or 65535, compared on the high byte of each sample (`apngdis` reduces 16 bits to 8 by the high
   byte: unverified, the plan's first task checks it). The generator stops on any sample that differs. Only 16-bit
   `OVER` with partial source alpha has no outside oracle: A6's hand-computed pixels check it, including a
   semi-transparent source over a semi-transparent canvas. Pillow is not used: its APNG
   reader pastes frames with their alpha as a mask and keeps non-alpha canvases, so it composites differently
   (architecture critic, 2026-12-02).
7. **Frame indexing.** Frame `i` is the `i`-th frame of the animation in `fcTL` order. When `IDAT` is preceded by an
   `fcTL` it is frame 0; when it is not (the default image is outside the animation) it is not a frame and is never
   shown, as browsers do. `FrameCount` is `acTL`'s `num_frames`. A file with a valid `acTL` of `num_frames` 1 is an
   animation of one frame (`Animation` set, the canvas format of Decision 8), not a still. A file without a valid
   `acTL` before `IDAT` is a still image with one frame, as today.
8. **Canvas format.** An APNG's frames are delivered in its native format with alpha added (`Gray8` → `GrayAlpha8`,
   `Rgb8` and palette → `Rgba8`, and the 16-bit counterparts; formats with alpha unchanged), because disposal to
   background makes pixels transparent. `ImageInfo.PixelFormat` of an APNG reports that format. A still PNG keeps
   today's native format.
9. **Broken animation falls back to the still image.** A defect the chunk walk sees in the animation chunks without
   reading image data (`acTL` or `fcTL` contents or CRC, a bad or out-of-order sequence number in an `fcTL` or in the
   4-byte prefix of an `fdAT`, a frame region outside the canvas, a frame count that disagrees with the `fcTL` chunks,
   a frame with no data) makes the file a still image of its `IDAT` default image: `FrameCount` 1, no `Animation`, the
   native still format, and a decode returns one `png.animation-ignored` warning whose message names the defect and
   the byte offset of the chunk (or the sequence number) that showed it. The defects form the closed list of §3 Chunk
   walk. Firefox is believed to show such files the same way (unverified; A23 asks the owner).
   `Identify` and every decode run the same walk, so they always agree on the outcome. An `fdAT` CRC failure or a
   corrupt zlib stream inside an `fdAT` is found only when that frame is inflated (its CRCs are checked just before,
   as `IDAT`'s are today, `PngChunkReader.cs:264`) and fails the decode with `MalformedFileException`; `DecodeFrames`
   may have delivered earlier frames by then. `Decode` of an earlier frame still succeeds. It does not fall back,
   because the reported frame count and format must not depend on which frame was asked for. When the default image is
   outside the animation the fallback still shows it.
10. **In-repo encoders keep their pixel format.** Automatic reduction is for API callers (the serving pipeline,
    darkcloud). `ExportService` forces the colour type and depth the export dialog chose (`Rgb` or `Rgba` from
    `PngOptions.Alpha`, 8 or 16 from `PngOptions.Depth`), so a 16-bit export stays 16-bit. `Alpha: false` now writes a
    true RGB file instead of an opaque RGBA one; `ForceOpaque` (`ExportService.cs:223-224`) still makes the pixels
    opaque first, so no `tRNS` key can appear, and only its comment (`:359-360`) is rewritten. This changes the
    `png8-opaque` golden of `ExportGoldenTests` and no other (A22). Every other in-repo caller of `new
    PngEncoderOptions()` — `DfpPreview` (`DfpPreview.cs:58`), `ClipboardCodec`, `SpineExport` (`SpineExport.cs:511`)
    and `ScmlExport` (`ScmlExport.cs:204`) — forces `Rgba` at its input's depth, so their bytes, the `.dfp`
    `preview.png` that `PreMoveDfp` reads and the DontStarve exports that `AnimExport.acceptance` reads through
    `Darkraise.Imaging.Testing.Png.Decode` (RGBA only) are unchanged. The test-support encoder `TestPng.Encode`
    (`tests/Darkraise.Imaging.Testing/TestPng.cs:23`) forces `Rgba` at its input's depth too, so the nine test files
    that build PNG input through it (five under `Games/DontStarve`, among them `ScmlFixtures`, whose PNGs
    `ScmlReaderTests` reads with the RGBA-only reader) see today's bytes, and no test outside the imaging folders is
    edited. Turning on `PngCodec.MetadataSupport` also changes an export with `MetadataPolicy.Preserve` with no
    `ExportService` edit (`ExportService.cs:208-220`): Decision 15.
11. **Orientation.** PNG decode reports the EXIF orientation (tag 0x0112 of IFD0) of its `eXIf` chunk; today it
    reports 1 whatever the chunk says. The encoder stamps each frame's `PixelBuffer.Orientation` into the EXIF block as
    the JPEG encoder does: `JpegExifOrientation` moves to `Codecs/ExifOrientation.cs` (internal) and both encoders use
    it. `Codecs/ExifOrientation.cs` holds both `Read` (moved from the private `JpegMetadataCollector.ReadOrientation`)
    and `Stamp`, and joins the source paths of both fuzz targets. Every frame's `ImageHeader.Orientation` carries the
    value (the engine bakes from the header, `TileRasterSink.cs:61`), so a PNG whose `eXIf` says 6 now opens upright,
    and so does a pasted one (`ClipboardCodec.cs:99`) (A21). An APNG encode stamps frame 0's `PixelBuffer.Orientation`.
12. **Limits (M2 register #12).** The PNG codec adopts `DecodeLimits.MaxMetadataBytes` with the JPEG epic's definition,
    charging only the chunks it keeps: the first `iCCP`, the first `eXIf` and the first XMP `iTXt`, together. Each kept
    chunk is charged its stored length before its body is allocated, and an `iCCP` or compressed XMP is charged again
    for whatever its inflated size adds past the stored length, checked before the inflate buffer grows; so a chunk
    costs the larger of its stored and inflated size. An `iTXt` is classified from its keyword (at most 80 bytes and its
    terminator, read first) and a non-XMP `iTXt`, like every other skipped chunk, is never allocated. Going over refuses
    the file with `ImageLimitExceededException` instead of today's silent skip of a chunk over the 16 MiB constant
    (`PngChunkReader.cs:49, 170, 417-418`), whose constant is removed. `DecodeLimits.cs` stays unchanged, so the
    "larger of stored and inflated size" rule is written in `PngCodec`'s XML doc and the README's PNG section.
13. **No APNG benchmark row.** R4 is judged on the existing `png.decode` and `png.encode` rows: an APNG frame decodes
    through the same inflate and unfilter path, and the patched libpng is a conformance tool only. Compositing has no
    native baseline row; M13's performance-budget epic owns any such row. `png.encode` keeps
    measuring what it measures today by forcing `ColorType` `Rgba` and `BitDepth` 8 (default options now reduce), as
    `BenchRowsTests.IndependentEncodeLength` (`BenchRowsTests.cs:170`) must too, and a `png.encode.auto` row is added
    (default options, the analysis pass included).
14. **Bench follow-ups.** M2 register #11 (bench #5 and #16 C17) was taken by the JPEG epic (JPEG register #3, done);
    it closes with the JPEG merge and is not this epic's.
15. **PNG export with `Preserve` metadata (owner, 2026-12-02: carry EXIF and XMP, A33).** With `MetadataSupport` on,
    `ExportService` hands EXIF (stamped upright) and XMP to the PNG encoder and warns only for IPTC, with no
    `ExportService` edit, reversing the earlier decision that "PNG and WebP warn rather than being wired"
    (`MetadataPreserveTests.cs:291`). `MetadataPreserveTests.Export_ToPngWithPreserve_SaysItCouldNotCarryTheMetadata`
    is rewritten to the new behaviour, and the comments of `OpenAsync_APngSource_CarriesNoBlocks` (`:125-126`) and
    `Export_Preserve_FromAPngWithRotatedExif_StampsOrientationUpright` (`:211-212`) are corrected.

Finish: merge

Worktree: in-place

## 1. Scope

In:

- **Decode (R17):** every PNG colour type and bit depth (gray 1/2/4/8/16, RGB 8/16, palette 1/2/4/8, gray-alpha 8/16,
  RGBA 8/16), `tRNS`, Adam7 — all decoded today and kept; APNG (`acTL`, `fcTL`, `fdAT`) composited frame by frame
  (§3), with loop count and delays; EXIF orientation reported (Decision 11).
- **Identify:** size, format, depth, frame count, loop count and delays, orientation, ICC, EXIF and XMP, reading chunk
  headers and the small chunks it keeps, no image data.
- **Encode (R17):** every colour type and legal bit depth, Adam7 on request, automatic exact reduction by default
  (§5), APNG from several frames, iCCP, eXIf and XMP written.
- **Untrusted input:** M2 register #12 in full (§4).
- **Programme duties:** the `conformance/png-apng` decode corpus and the `conformance/png-encode` corpus (R5), the
  `png-decode` fuzz target extended to APNG (R3), one benchmark row (R4), a NativeAOT check, documentation (R7),
  origin headers for the `apngdis` blend (R6).

Out:

- IPTC, text chunks other than XMP (`tEXt`, `zTXt`, other `iTXt` keywords), `sRGB`, `gAMA`, `cHRM`, `cICP`, `mDCV`,
  `cLLI`, `sBIT`, `bKGD`, `pHYs`, `tIME` on decode and encode (Decision 5); gamma and colour are never applied.
- Lossy palette quantization; encoding a one-frame APNG; frame-level optimisation beyond the cropped `SOURCE` frames of
  §5 (no `OVER` or `PREVIOUS` search, no merging of equal frames); `DecodeRequest.TargetSize` (PNG cannot scale and
  ignores it, as now).
- Raw (uncomposited) frame access (Decision 3).

## 2. Public API

### 2.1 The codec

`Darkraise.Imaging.Codecs.Png.PngCodec`, stateless and safe to call concurrently:

- `Capabilities`: `Decode | Encode | MultiFrameDecode | MultiFrameEncode`. `MetadataSupport`: `IccProfile | Exif | Xmp`.
- `EncodeFormats`: `Gray8`, `Gray16`, `GrayAlpha8`, `GrayAlpha16`, `Rgb8`, `Rgb16`, `Rgba8`, `Rgba16`, `Bgra8`,
  `Bgra16`.
- `PngEncoderOptions` gains `ColorType` (`PngColorType?`, null = automatic), `BitDepth` (`int?`, null = automatic),
  `Interlace` (`bool`, default false) and `LoopCount` (`int`, default 0 = forever; negative throws
  `ArgumentOutOfRangeException` when set). `PngColorType` becomes a public enum (`Gray` 0, `Rgb` 2, `Palette` 3,
  `GrayAlpha` 4, `Rgba` 6), moved out of `PngChunkReader.cs` into its own file; the XML doc of `PngEncoderOptions` stops
  saying that metadata is ignored, and the class summary of `PngCodec` is rewritten.

### 2.2 Shared codec API

- **`AnimationInfo`**, a public sealed record declared as `ImageInfo` is (a parameterless constructor and `required`
  init properties, so later epics can add members without breaking callers): `LoopCount`, the number of times the
  animation plays, 0 meaning forever (GIF and WebP map onto it), and `FrameDelays`, frame `i`'s delay at index `i`.
  **`ImageInfo.Animation`** (`AnimationInfo?`, default null) is set for an animated image whose frames the codec can
  list without decoding them; null with a non-null `FrameCount` means a still image, null with a null `FrameCount`
  means not known without decoding. APNG fills it in `Identify`. A delay of `delay_num / delay_den` seconds (a
  `delay_den` of 0 meaning 100) becomes `(delay_num × 10,000,000 + den / 2) / den` ticks in integer arithmetic, and the
  manifest's `delayTicks` are computed by the reference tool the same way. The record compares `FrameDelays` element
  by element (its own `Equals` and `GetHashCode`), so two `ImageInfo` values with equal animations and the same other
  members are equal.
- **`IFrameSink`**, a public interface with one member, `IPixelSink? BeginFrame(int index, TimeSpan delay)`: the codec
  calls it before each frame it delivers and writes the frame to the returned sink (`Begin` once, then `WriteRows`);
  returning null ends the decode after that call, with no further frame composited. Every row of frame `i` is written
  before `BeginFrame(i + 1)` is called or `DecodeFrames` returns, which is how a caller knows a frame is complete; after
  an exception the last frame begun may be incomplete.
- **`IImageCodec.DecodeFrames(IByteSource source, DecodeRequest request, IFrameSink sink, CancellationToken
  cancellationToken)`** returns `ImageInfo` as `Decode` does and delivers frames `request.Frame` onwards in order, each
  composited, each cropped to `request.Region` when one is set; frames before `request.Frame` are composited but not
  delivered. A decode that fails may already have delivered earlier frames. Its default implementation, for codecs
  that do not override it: a codec without `MultiFrameDecode` delivers frame 0 through `Decode` (the frame's delay
  zero) and returns `Decode`'s `ImageInfo`, whatever its `FrameCount` says, or, when the sink returns null for frame
  0, returns `Identify`'s `ImageInfo` without decoding; a codec with `MultiFrameDecode` that does not override it
  throws `NotSupportedException`. No repeated-`Decode` loop is offered: every multi-frame format in
  the programme composites from earlier frames, where such a loop is quadratic. `PngCodec` overrides it with one pass;
  a still PNG delivers one frame with delay zero.
- **`CodecRegistry.DecodeFrames(IByteSource, DecodeRequest, IFrameSink, string? extensionHint = null,
  CancellationToken = default)`** resolves the decoder and wraps failures exactly as `Decode` does
  (`CodecRegistry.cs:100-118`, including the `Region` and `TargetSize` refusal).
- `Decode` with `Frame` = N on an APNG returns the composited frame N. A frame index at or past `FrameCount` is a
  caller's error: `PngCodec` throws `ArgumentOutOfRangeException`, and so do `CodecRegistry.Decode`, `DecodeToBuffer`,
  `DecodeRegion` and `DecodeFrames`, which for `Frame` > 0 on a `MultiFrameDecode` codec run its `Identify` first and
  refuse the index themselves (a codec's own `ArgumentException` still becomes `CodecFaultException` through
  `Invoke`, `CodecRegistry.cs:312-318`, as today). When `Identify` reports a null `FrameCount` the registry cannot
  refuse the index and passes the request through, so the codec's own range failure arrives as `CodecFaultException`;
  the `CodecRegistry.Decode` XML doc says so, since GIF may report null. Encode option errors (A14) are thrown by `PngCodec.Encode`; through
  `CodecRegistry.Encode` they are wrapped as every codec's are today, and A14 tests the codec.
- Warning code `png.animation-ignored` (Decision 9). `DocumentManager` maps it to
  `ImportWarningKind.RecoveredCorruptData` through its existing loop (`DocumentManager.Open.cs:505-506`).
- `EncodeFrame.Delay` is the APNG frame delay (unchanged type).

GIF (R18) and WebP (R19) implement the same members in their epics; this epic changes no other codec.

## 3. Decoder

**Chunk walk.** `PngChunkReader.Read` additionally keeps `acTL`, `fcTL` and `fdAT`. The `acTL` is checked in this
order: its length (8), its CRC, `num_frames` at least 1 (each a fallback defect), then `num_frames` at most
`DecodeLimits.MaxFrames` (over it: `ImageLimitExceededException`, which is not a fallback). The animation is then
validated in the same pass against this closed list of defects, each a fallback (Decision 9):

1. Position: the chunk grammar is `acTL` before the first `IDAT`; at most one `fcTL` before `IDAT`; after the last
   `IDAT`, groups of one `fcTL` followed by one or more `fdAT`. Any other position of these three types is a defect
   (a second `acTL`, or an `acTL` after `IDAT`, is instead ignored, as the APNG rules say).
2. Length: an `fcTL` whose length is not 26 or an `fdAT` under 4 bytes, decided from the length field before the body
   is read (the rule `PngChunkReader.cs:154-155` applies to `IHDR`).
3. CRC: of an `acTL` or `fcTL` (both read whole).
4. Range: any four-byte field above 2^31 − 1 (`num_frames`, `num_plays`, sequence numbers, widths, heights, offsets);
   a region with width or height 0 or outside the canvas (sums in 64 bits); frame 0's region not the whole canvas at
   offset (0, 0) when `IDAT` is frame 0; a dispose or blend op out of range.
5. Sequence: sequence numbers not 0, 1, 2, … across `fcTL` and `fdAT` in file order (of an `fdAT` the walk reads only
   this 4-byte prefix).
6. Count: an `fcTL` past `num_frames` (the walk stops there, so its frame list never holds more than `MaxFrames` + 1
   entries), or fewer `fcTL` chunks than `num_frames`.
7. Data: a frame with no data chunk (`IDAT` for frame 0 when it is in the animation, `fdAT` otherwise); a data chunk
   with zero payload bytes is not a defect by itself, and an empty frame stream then fails at inflate. `fdAT` payloads (after the sequence number) become each
frame's data segments, read through the same `ImageDataStream` as `IDAT`; their CRCs are checked just before the frame
is inflated, as `IDAT`'s are (`VerifyImageData`), and a failure there is `MalformedFileException`. A second `acTL`, or
an `acTL` after `IDAT`, is ignored as the APNG rules say.

**Frames.** Each frame is decoded at its region size by the existing sequential or Adam7 path (`PngNativeRows` with the
file's IHDR depth, colour type, palette and `tRNS`), converted to the canvas format (Decision 8), and composited.

**Compositing.** The canvas starts transparent black (all samples zero). For frame `i`: if its blend op is `SOURCE`,
its region's canvas pixels are replaced; if `OVER`, each pixel is blended with the `apngdis` 2.9 integer rule at the
canvas depth `M` (255 or 65535): a source alpha of `M` replaces; a source alpha of 0 leaves the canvas; otherwise, if
the canvas alpha is 0 the source replaces, else `u = sa·M`, `v = (M − sa)·da`, `al = u + v`, each colour sample becomes
`(s·u + d·v) / al` and the alpha `al / M`, all integer divisions truncating, computed in 64-bit integers. Frame 0's
`OVER` behaves as `SOURCE` on the empty canvas. After the frame is delivered, its dispose op applies: `NONE` keeps the
canvas, `BACKGROUND` clears the region to transparent black, `PREVIOUS` restores the region to its content before the
frame (a copy of the region taken before compositing; frame 0's `PREVIOUS` behaves as `BACKGROUND`). Gray-alpha
canvases blend the gray sample as a colour sample. The blend is ported from `apngdis` 2.9 (zlib licence) and its file
carries an origin header (R6).

**Output.** `Decode(Frame = N)` composites frames 0..N and delivers frame N. `DecodeFrames` composites every frame once
and delivers from `request.Frame`. A sink implementing `IFormatChoosingSink` is offered the canvas format and, for an
`Rgba8` or `Rgba16` canvas, `Bgra8` or `Bgra16`, as the still path offers BGRA today (`PngCodec.cs:232-238`); a still
image is offered what it is offered now. `request.Region` crops each delivered frame; the existing early stop after the
region's last row applies only to a still, non-interlaced image.

**Memory.** The walk records, per frame, only the offset of its first data chunk and the number of data chunks;
`ImageDataStream` and the CRC pass re-read the 8-byte chunk headers as they go, so a file of many tiny `IDAT` or `fdAT`
chunks costs `Identify` no more heap than its frame count (today one 16-byte entry per `IDAT`,
`PngChunkReader.cs:85, 139`). One canvas, one region-sized copy for `PREVIOUS`, one frame's rows at a time, and for an Adam7 frame the
existing pass buffer (`PngCodec.cs:326-330`, sized by the frame's region). Before the canvas is allocated, the canvas
bytes, doubled when any frame uses `PREVIOUS`, plus the largest frame's Adam7 buffer, are checked against
`MaxDecompressedBytes`, and a canvas or `PREVIOUS` copy over `Array.MaxLength` bytes throws
`ImageLimitExceededException`, as the Adam7 buffer does (`PngCodec.cs:328-329`). The raw (filtered) bytes a call inflates are summed as it goes and checked against
`MaxDecompressedBytes` before each frame is inflated: frames 0..N for `Decode(Frame = N)`, every frame for
`DecodeFrames`; `Identify` inflates nothing and checks no sum, so a long animation identifies and opens at frame 0
under the editor's limits. The deflate-ratio check (`PngCodec.cs:86-89`) applies per frame.

## 4. Untrusted input (R2, gate 7, M2 register #12)

- **Caps before allocation:** dimensions and pixels (`CheckImage`, as now), frame count (`MaxFrames`, from `acTL`,
  before any per-frame list is sized: the walk sizes its frame list from the `fcTL` chunks it has read, never from
  `num_frames`), each frame's region (inside the IHDR canvas, already capped), the canvas and the raw bytes each call
  inflates (`MaxDecompressedBytes`, §3 Memory), metadata (`MaxMetadataBytes`, Decision 12: a kept chunk's stored
  length before its body is allocated, its inflated growth before the inflate buffer grows, a non-XMP `iTXt` never
  allocated), input (`MaxInputBytes`, through the registry as now).
- **Cancellation:** the chunk walk checks the token whenever it has read 1 MiB since the last check (headers, kept
  chunk bodies and CRC slices together) and at least every 4,096 chunks; the CRC check of an unknown critical chunk
  and the metadata inflate loops (iCCP, compressed iTXt) take the caller's token and check it every 64 KiB; each
  frame's row loop checks it per band of at most 256 rows (`BandRows`), as the still path does; compositing checks it
  once per frame and per 256 region rows.
- **Typed failures:** malformed input fails only with `MalformedFileException`, `UnsupportedFormatException` or
  `ImageLimitExceededException`.
- **Fuzz target** `png-decode` (asset `fuzz.png-decode`): `Identify`, then, chosen by the selector byte, either
  `DecodeFrames` over every frame or `Decode` of one frame, under its existing limits
  (`PngDecodeTarget.cs:86-93`) with `MaxFrames` 64, its seeds gaining the `conformance/png-apng` cases. Its oracle
  also fails an input whose decode reports a `FrameCount`, `Animation` or `PixelFormat` different from `Identify`'s.
  The selector byte keeps its existing meaning (`selector % 3` the sink and region mode, `(selector / 3) % 2` the CRC
  repair, `PngDecodeTarget.cs:78-79`) and uses `selector / 6` for the new choice (even: `DecodeFrames`; odd: `Decode`
  of frame `(selector / 12) % FrameCount`), so a stored input keeps its mode and repair. The
  per-frame sinks (one `ContractSink` per frame, since a `ContractSink` refuses a second `Begin`) and the agreement check
  live in `PngDecodeTarget.cs`, where a contract violation or a disagreement ends the run with an exception outside
  the expected set; `FuzzTarget.cs`, `FuzzOracle.cs`, `ContractSink.cs` and `FuzzVerdict.cs`, which other targets
  (some of another programme) list, stay unchanged. The worst case under the target's limits, a 1 MiB input holding a
  2048×2048 16-bit RGBA canvas and 64 one-pixel frames each delivered at canvas size, is added as a seed; the plan
  records its instrumented run time and lowers the target's `MaxFrames` or `MaxPixels` if it passes 2 seconds, so the
  10-second hang bound holds with margin. `FuzzBudgets` are re-derived for the frame loop. `AnimationInfo.cs`,
  `IFrameSink.cs` and `ExifOrientation.cs` join its source paths (`PngDecodeTarget.cs:23-58`), `ExifOrientation.cs`
  joins `jpeg-decode`'s, and `PngCrcRepair` repairs `acTL`, `fcTL` and `fdAT` CRCs as it does the others. The epic
  leaves `DecodeLimits.cs` and `CodecCapabilities.cs` unchanged. It changes `IImageCodec.cs` and `ImageInfo.cs`, which
  `png-decode` and `jpeg-decode` both list (`PngDecodeTarget.cs:31, 35`, `JpegDecodeTarget.cs:57, 61`), and moves code
  out of `Codecs/Jpeg/` (a `jpeg-decode` path), so gate 4 needs two 61-minute campaigns on the final code, `png-decode`
  and `jpeg-decode`, after the last merge of `master`; if the plan must change any of the four shared fuzz files, it
  counts and runs a campaign for every target listing them.

## 5. Encoder

**Choosing the form.** The encoder gathers, over every frame, whether all alpha samples are at maximum, whether every
pixel has R = G = B, whether every 16-bit sample is a multiple of 257, the distinct colours (stopping at 257), and the
candidate `tRNS` key (alpha only 0 or maximum, every transparent pixel the same colour `c`, no opaque pixel of colour
`c`). Colours are distinct (R, G, B, A) tuples. The exact candidate forms are: gray at depth `d` of 1, 2, 4, 8 or 16 (at most the input's sample depth) when every
value equals the bit replication, to the input's sample depth, of its own top `d` bits (the decoder widens by
replication); gray-alpha 8 or 16; palette at depth 1, 2, 4 or 8 for at most 2, 4, 16
or 256 distinct colours whose samples are 8-bit exact (8-bit input, or 16-bit samples that are multiples of 257); RGB 8 or 16; RGBA 8 or 16; gray and RGB forms carry the `tRNS` key when
alpha needs it and the key exists, and are not candidates when alpha is needed and no key exists. Among the
candidates the encoder takes the fewest bits per pixel (gray `d`, gray-alpha `2d`, palette `d`, RGB `3d`, RGBA `4d`),
ties going to the earlier of gray, palette, RGB, gray-alpha, RGBA. Palette entries are ordered by first appearance in
raster order, frame by frame, then stably partitioned so entries with alpha below maximum come first and `tRNS` ends
at the last of them. Input in `Bgra*` is read as RGBA.

**Overrides.** `ColorType` restricts the candidates to that type and `BitDepth` to that depth; the depth must be legal
for the type (gray 1/2/4/8/16, RGB 8/16, palette 1/2/4/8, gray-alpha 8/16, RGBA 8/16), not above the input's sample
depth, and the form must hold every pixel exactly, otherwise `ArgumentException` naming the reason, before any byte is written. `Interlace` writes Adam7.

**Animation.** One frame writes a still PNG (no `acTL`). More frames write an APNG: every frame must have frame 0's
size and pixel format (`ArgumentException` otherwise); frame 0 is the `IDAT` image and the first animation frame; each later frame is
cropped to the bounding box of the pixels that differ from the previous frame (a 1×1 region at (0, 0) when none
differ), with dispose `NONE` and blend `SOURCE`, so the composited result equals the input exactly. The delay is
written in whole milliseconds, truncated (documented on `PngEncoderOptions`; the decoder rounds to the nearest tick),
as `(ms, 1000)` when at most 65,535 ms, else in whole seconds as `(s, 1)` up to 65,535 s; a negative delay or a longer
one throws `ArgumentException`. `LoopCount` becomes `num_plays`.

**Buffering.** `acTL` needs the frame count before `IDAT`, and the caller may reuse a frame's buffer once the
enumerator advances (`EncodeFrame.cs:6`). So the encoder first reads the sequence's count without enumerating it when
the sequence has one (`ICollection<EncodeFrame>` or `IReadOnlyCollection<EncodeFrame>`; `CodecRegistry`'s `FrameGuard`,
`CodecRegistry.cs:324`: the registry wraps a sequence that implements `ICollection<EncodeFrame>` or
`IReadOnlyCollection<EncodeFrame>` in a guard that implements `IReadOnlyCollection<EncodeFrame>` and returns that
count, and any other sequence in today's guard, which reports none; neither guard enumerates the sequence to count it). A count of 1 encodes the frame
in place with no copy in every mode: an analysis pass over the caller's buffer first when the form is automatic or not
the input's own, then the write. A sequence that reports one frame and yields a second throws `ArgumentException` after
the file was written (documented). Every other encode (several frames, or no count) copies each frame into pooled
memory as it is pulled, checks every frame and every option, and only then writes the first byte, so A14 holds for
every encode. The cost of a multi-frame encode, the sum of its frames' sizes, is documented on `PngEncoderOptions` and
not capped: the frames are the caller's own data, not untrusted input, and a capped fallback would make the output
depend on the frames' sizes. A later epic may stream several frames from a known count without an API change. Every
in-repo caller of Decision 10 passes one frame in a collection, so none copies. The analysis pass, the frame copies and
the frame differencing check the token every 256 rows.

**Chunks** in order: `IHDR`, `acTL`, `iCCP` (profile name `ICC Profile`, deflated), `eXIf` (the EXIF block with the
orientation stamped, Decision 11), `iTXt` (keyword `XML:com.adobe.xmp`, uncompressed), `PLTE`, `tRNS`, then `fcTL`
and `IDAT`, then `fcTL` and `fdAT` per later frame, `IEND`. `IDAT` and `fdAT` data are split at 1 MiB as today. Rows use
the existing filter selection and zlib stream (`CompressionLevel` as today); filtering of sub-byte depths and palettes
uses filter `None`, as libpng's default heuristic does for them.

## 6. Conformance corpora (R5)

- **`conformance/png`** (PngSuite, libpng 1.6.48) is unchanged and still passes through frame 0; it has no `pending`
  mark today and none is added (M2 register #10).
- **`conformance/png-apng`** (asset `conformance.png-apng`, gate `commit`, in LFS, at most 2 MiB): files written by
  `tools/conformance/apng_generate.py` (a deterministic Python writer of chunk streams, independent of the C# encoder)
  covering every colour type and depth with and without Adam7, each dispose op with each blend op, regions at the
  canvas edges and 1×1, `IDAT` inside and outside the animation, a one-frame animation, `num_plays` 0 and 3,
  `delay_den` 0 and 256, and the fallback cases of Decision 9 (at least one per defect of the closed list of §3), plus
  the fuzz worst case of §4. A guard test fails unless the manifest holds each of the 15 (colour type, depth) pairs with
  and without Adam7, each dispose op with each blend op at 8 and 16 bits, `IDAT` inside and outside the animation, a
  one-frame animation and one fallback case per defect; references from `apng_reference` (Decision 6) as one canonical
  `rgba16` PAM per frame, `references/<id>-<frame>.pam`. A manifest case of an animated file carries `frames` (the
  reference paths in order), `loopCount` and `delayTicks`; a fallback case carries one reference (plain libpng's still
  decode, from `png_reference.c`) and `warnings: ["png.animation-ignored"]`. `ConformanceRunner` decodes a case with
  `frames` through `DecodeFrames` and compares every frame at zero tolerance, plus the loop count and delays.
  `generate.py` gains the `png-apng` entry (tolerance row `conformance/png`, the patched build recipe, the `apngdis`
  build and cross-check of Decision 6); `references=png-apng` generates it and `png-apng:verify` checks it.
  `conformance_pending.py` maps `png-apng` to `Codecs/Png/` by its existing prefix rule. The corpus is generated
  because no public APNG corpus ships a reference decoder's output: the APNG project's sample files and browser
  reftests carry expected renderings for a person to compare, not decoded pixels, and their licences were not
  confirmed; R5's oracle here is the reference decoders of Decision 6, run over a generated matrix as the JPEG epic's
  `jpeg_generate` matrix is.
- **`conformance/png-encode`** (asset `conformance.png-encode`, gate `commit`, `encode.json` as `jpeg-encode` has it):
  sources (1×1, 7×3, 33×65, a photograph crop, 2-level and 4-level and 16-level gray images on the replication grid,
  a 3-colour image, a few-colour image with partial alpha, an image with one transparent key colour at 8 and 16 bits,
  a three-frame animation, and a source with an ICC profile libpng accepts without warning, EXIF and XMP) × the
  `EncodeFormat`s that hold them × automatic and every legal forced form, each with and without Adam7. A guard test
  fails unless the manifest holds, with and without Adam7, at least one case for each of the 15 legal (colour type,
  depth) pairs, plus palette with `tRNS`, an 8-bit and a 16-bit `tRNS` key, and each automatic choice of §5. Each case
  records the SHA-256 of the managed encoder's output; the encode theory re-encodes and compares it, and
  `references=png-encode` decodes every recorded output with `apng_reference` and fails unless its pixels (every
  frame) equal the source's after canonical widening, libpng reported no error or warning, and the metadata case's
  `png_get_iCCP`, `png_get_eXIf_1` and XMP `iTXt` text equal the source's bytes (EXIF apart from the orientation
  entry, for a block that holds the tag). The corpus is capped at 600 cases and 4 MiB, enforced by the generator as
  `check_caps` enforces the decode corpora's. The recorded bytes come from the runtime's native zlib (`ZLibStream`,
  `PngCodec.cs:171`), not from managed code as `jpeg-encode`'s do, so task (3) encodes the corpus under the JIT and
  NativeAOT on linux-x64 and in the Windows and macOS legs before pinning. If the bytes agree, the full-file SHA-256
  is kept and the .NET runtime version is recorded in `encode.json`'s reference block; if they differ, each case is
  hashed with its `IDAT` and `fdAT` streams replaced by their inflated bytes, which still pins form, filters, palette
  order and chunk order. A31's recorded bytes follow the same rule.

## 7. Registry, engine and existing tests

- `PngCodec` stays in `CodecRegistry.CreateDefault()`; WIC has no PNG codec, so Windows routing is unchanged.
- `DocumentManager` opens frame 0, now the composited first animation frame of an APNG (Decisions 7 and 8); a still
  PNG opens as today. `ExportService`, `DfpPreview`, `ClipboardCodec`, `SpineExport` and `ScmlExport` force their
  forms (Decision 10).
- Tests that assert today's behaviour change with it: `PngCodecEncodeTests` (no ancillary chunks written);
  `PngEncoderTests.Encode_WritesAnRgbaImageWithNoAncillaryChunks` (all-zero pixels now reduce to gray 1 with a key) and
  `PngEncoderTests.Encode_AnAlphaOnlyFormat_IsRefused` (`Gray8` becomes legal); the frame-0-only assertions of the codec
  architecture tests (`CodecRegistry` refusing frame 1 for PNG); `BenchRowsTests.IndependentEncodeLength` and
  `BenchRowsTests.Encode_DifferentEncoder_GivesDifferentChecksum` (Decision 13); `aot-matrix.acceptance.cs`'s
  `a7_png_checks_cover_every_encode_format` (§8); and on Windows `ExportGoldenTests`' `png8-opaque` hash and
  `MetadataPreserveTests.Export_ToPngWithPreserve_SaysItCouldNotCarryTheMetadata` (Decision 15, A22). The move of
  `JpegExifOrientation` (Decision 11) also edits `ExportService.cs:286` and `JpegEncodeMetadataTests` (eight
  references).
- Protected, with unchanged bytes (Decision 10): `PreMoveDfp`, `AnimExport.acceptance`, `ScmlReaderTests` and every
  other test that builds PNG input through `TestPng.Encode`. Task (3) opens with an inventory of every test that calls a
  PNG encode with default options or reads PNG output this epic's code writes, from a search of the test projects; any
  it finds outside these lists is a finding for the owner, not an edit of a foreign test.

## 8. Benchmarks, NativeAOT, documentation

- **Rows:** `png.encode.auto` (the `benchmark.png` images, default options), `bar` 2.0, `gated` false, `compare`
  `exact`, native side libpng's encode of the same RGBA input as `png.encode`.
- **NativeAOT:** the `Darkraise.AotTests` codec module checks an APNG `DecodeFrames`, an automatic encode of a
  palette-reducible image, and a round trip of each new encode format (`Gray8`, `Gray16`, `GrayAlpha8`, `GrayAlpha16`,
  `Rgb8`, `Rgb16`), which `a7_png_checks_cover_every_encode_format` (`aot-matrix.acceptance.cs:556-567`) requires, under
  `--expect v128` and `--expect v128,v256`. Each compares structure and a round trip, not a byte checksum.
- **Documentation:** XML docs on every new public member (CS1591 is an error in `Codecs/`), a `## PNG` section in
  `src/Darkraise/Imaging/README.md` whose sample (decode every frame of an APNG with `DecodeFrames`, encode two frames)
  is held by `CodecDocumentationTests` (gate 8); `THIRD-PARTY-NOTICES.md` gains `apngdis`.

## 9. Testing

Unit tests on hand-built chunk streams: the walk's every animation defect (fallback) and every limit; each dispose and
blend op on 8- and 16-bit canvases against hand-computed pixels; delay conversion; encoder form choice for each rule
and tie; every override error; cropping; chunk order. The `png-apng` decode theory and the `png-encode` theory.
Round trips: every `EncodeFormat` × automatic and forced forms × interlace, and animations, decoded back equal.
Cancellation: a source that cancels inside `ReadAt` during the walk, a sink that cancels in `WriteRows` of frame 2, and
the metadata inflate over a source that cancels. Concurrency: one `PngCodec` decoding 8 files on parallel threads
equals serial decodes.

## 10. Plan shape

Suggested cut for dforge:writing-plans: (1) the first task: `apng_reference` and `apngdis` built from their pins, the
generator, the `png-apng` corpus and the cross-check of Decision 6, before any C#; it also records whether the pool's
`libpng-dev` already has `PNG_APNG_SUPPORTED`. It runs as `generate.py` on the dev host under the memory cap, or as a
`references=png-apng` dispatch on the pushed branch if the owner consents to that early CI run at the spec review.
Exit rule: a case `apngdis` cannot read is listed and covered by a hand-computed test instead; if `apngdis` does not
build, or disagrees with `apng_reference` on a case the PNG Third Edition's text does not settle, the task stops and
returns to the owner; (2) the walk, limits and cancellation of §4, the
shared API, APNG compositing, `Decode`/`DecodeFrames`, the fallback; (3) the test inventory of §7, the encoder's form
choice, overrides, buffering, animation and metadata, the in-repo callers, the `png-encode` corpus; (4) bench row, fuzz target, NativeAOT check,
documentation, the Windows dispatch, gates. The branch merges `master` before its gates (gate 1).

## Acceptance

A statement that names no entry point is tested on `PngCodec`'s own members.

A1. [test, high] Every `decode` row of `conformance/png` still decodes through `CodecRegistry.CreateDefault()` to the reference's samples at zero tolerance, and its manifest has no `pending` mark.
A2. [test, high] Every animated case of `conformance/png-apng` decodes through `CodecRegistry.DecodeFrames` to frames equal to the reference's at zero tolerance, with the reference's frame count, loop count and delays; `CodecRegistry.Decode` with `Frame` = N returns the same pixels as the N-th frame of `DecodeFrames`; and the manifest guard of §6 passes.
A3. [test, high] Every fallback case of `conformance/png-apng` decodes to the still image equal to plain libpng's, with `FrameCount` 1, `Animation` null and `Warnings` equal to one `png.animation-ignored` warning whose message names the defect and the chunk's byte offset or sequence number. For a file whose frame 3 has a failing `fdAT` CRC or a corrupt zlib stream, `Decode` of frames 0-2 succeeds, while `Decode` of frame 3 or later and `DecodeFrames` fail with `MalformedFileException`.
A4. [test, high] `Identify` on an APNG returns `FrameCount`, `Animation` (loop count and every delay, `delay_den` 0 read as 100) and the canvas pixel format, reading no `IDAT` or `fdAT` payload (a counting `IByteSource`).
A5. [test, high] An APNG whose `IDAT` has no `fcTL` before it delivers the `fcTL` frames only, and its frame 0 is the first `fcTL` frame; an APNG with a valid `acTL` of `num_frames` 1 reports `FrameCount` 1, a non-null `Animation` and the canvas format of Decision 8.
A6. [test, high] Each dispose op (`NONE`, `BACKGROUND`, `PREVIOUS`) with each blend op (`SOURCE`, `OVER`), on 8- and 16-bit canvases, including a semi-transparent source over a semi-transparent canvas at both depths, gives the pixels of §3's rule computed by hand in the test.
A7. [test, high] `DecodeFrames` with `Frame` = 2 delivers frames 2.. only; a frame sink returning null from `BeginFrame(3, …)` ends the decode with frames 2 and 3's `BeginFrame` calls made and only frame 2 written; every row of a frame is written before the next `BeginFrame` call or the return; `Region` crops every delivered frame.
A8. [test, neg, high] `num_frames` over `MaxFrames`; raw bytes over `MaxDecompressedBytes` among the frames one call inflates; a canvas (doubled with `PREVIOUS`, plus the Adam7 buffer) over `MaxDecompressedBytes`; metadata over `MaxMetadataBytes` (iCCP inflated, eXIf, XMP together); a 64 MiB `fcTL` length falls back without allocating its body; and a kept `iCCP` body of 64 MiB stored length under a 16 MiB `MaxMetadataBytes` each throw `ImageLimitExceededException` before any allocation sized by the offending value (`AllocationHook`); a 64 MiB non-XMP `iTXt` is skipped with no allocation over 1 KiB; `Identify` and `Decode(Frame = 0)` of a 500-frame APNG whose frames sum past `MaxDecompressedBytes` but whose frame 0 does not both succeed.
A9. [test, neg, high] A token cancelled during the chunk walk (after 1 MiB of reads or 4,096 chunks), during an unknown critical chunk's CRC check, during an iCCP inflate, inside frame 2's rows or during compositing ends the operation with `OperationCanceledException` before the next check point of §4.
A10. [test, neg, high] Every `refuse` row and every fuzz seed fails, if it fails, only with `MalformedFileException`, `UnsupportedFormatException` or `ImageLimitExceededException`.
A11. [test, high] Encoding with default options picks the form §5 defines: an opaque `Rgba8` image of 3 colours writes palette depth 2 with no `tRNS`; a `Gray16` image of more than 16 gray levels whose samples are multiples of 257 writes gray 8; a gray image of values 0 and 255 writes gray 1; an `Rgba8` image of more than 256 colours with one fully transparent key colour writes RGB with a `tRNS` key; a 300-colour opaque image writes RGB 8.
A12. [test, high] Every case of `conformance/png-encode` encodes to its recorded hash (full-file SHA-256, or the inflated-stream hash of §6 if the legs' bytes differ) on every leg that runs it; its guard test finds, with and without Adam7, every one of the 15 legal (colour type, depth) pairs, palette with `tRNS`, 8- and 16-bit `tRNS` keys and each automatic choice of §5; and the `references=png-encode` dispatch decodes every recorded output with libpng-apng to the source's pixels with no libpng error or warning and the metadata case's ICC, EXIF (apart from orientation) and XMP equal to the source's bytes.
A13. [test, high] Every `EncodeFormat`, encoded automatically, with every legal forced colour type and depth that holds it, and with `Interlace` true, decodes back through `PngCodec` to pixels equal to the input after conversion to the input format.
A14. [test, neg, high] `PngCodec.Encode`, given a forced colour type or depth that cannot hold the pixels of any frame exactly (frame 2 of three included), a depth illegal for the colour type, frames of different sizes or pixel formats, a forced depth above the input's sample depth, a negative or over-65,535-second delay, a frame outside `EncodeFormats`, or an empty sequence, throws `ArgumentException` and writes nothing to the output stream; a forced-form error is tested both through a counted one-frame collection and through an uncounted sequence. A sequence that reports a count of 1 and yields a second frame throws `ArgumentException` from `PngCodec.Encode` after a complete still PNG of the first frame was written.
A15. [test, high] Encoding three frames with delays 40 ms, 1.5 s and 70 s and `LoopCount` 3 writes an APNG whose `acTL` holds 3 frames and 3 plays, whose delays read back as 40 ms, 1,500 ms and 70 s, whose later frames' `fcTL` regions are the bounding boxes of the changed pixels, and whose `DecodeFrames` returns the input frames exactly.
A16. [test, high] Encoding with ICC, EXIF and XMP metadata writes `iCCP`, `eXIf` and the XMP `iTXt` before `PLTE` and `IDAT`, and decoding returns the ICC and XMP byte-identical and the EXIF byte-identical except, for a block that holds tag 0x0112, that entry, which equals the frame's orientation; an APNG carries frame 0's orientation.
A17. [test, neg, high] A one-frame encode writes no `acTL`, `fcTL` or `fdAT`, both from a counted one-frame collection and from an uncounted sequence yielding one frame; a three-frame iterator encoded through `CodecRegistry.Encode` is enumerated exactly once.
A18. [test, high] One `PngCodec` instance decoding 8 different corpus files (still and animated) on parallel threads returns the same pixels as decoding them one by one.
A19. [test, high] Through the default `IImageCodec.DecodeFrames`, a codec without `MultiFrameDecode` delivers frame 0 only, with delay zero and `Decode`'s `ImageInfo`, or returns `Identify`'s `ImageInfo` when the sink returns null for frame 0; a codec with `MultiFrameDecode` that does not override it throws `NotSupportedException`.
A20. [test, high] Fuzz target `png-decode` runs `DecodeFrames` over every frame or `Decode` of one frame, by its selector byte, with `MaxFrames` 64 and APNG seeds, among them the worst-case seed of §4 whose instrumented run takes under 2 seconds, its oracle failing an input whose decode disagrees with `Identify`; the ledger holds a clean campaign of at least 61 minutes on the epic's final code for it and for `jpeg-decode`, and `tools/gates/fuzz_floor.py` prints `fuzz floor: met`.
A21. [test, confirmed] A PNG whose `eXIf` holds orientation 6 reports `Orientation` 6 from `PngCodec.Identify` and in every frame's `ImageHeader`, and opening it through `DocumentManager` yields the rotated (upright) image.
A22. [test, confirmed] On a `windows=true` dispatch the Win32UI suite passes with only the `png8-opaque` hash of `ExportGoldenTests` re-pinned (that export now writes true RGB) and the Preserve test of Decision 15 rewritten, every other PNG export golden unchanged; and on Linux a document with transparent pixels exported with `Alpha: false` writes a colour type 2 file with no `tRNS` chunk and opaque pixels.
A23. [test, confirmed] An APNG with a broken animation chunk opens in the editor as its still default image with one `RecoveredCorruptData` import warning whose text contains `png.animation-ignored`, instead of failing.
A24. [test, high] Bench row `png.encode.auto` runs in a `bench=true` dispatch against libpng with `compare` `exact`, and `png.decode` and `png.encode` still run.
A25. [test, high] `darkraise-aot` runs the APNG decode, automatic encode and `Gray8`, `Gray16`, `GrayAlpha8`, `GrayAlpha16`, `Rgb8` and `Rgb16` round-trip checks under `--expect v128` and `--expect v128,v256`, and `ModuleGuardTests` and `a7_png_checks_cover_every_encode_format` pass.
A26. [test, neg, high] The change adds no project (gate 2) and no native import (`CorePortabilityTests`), and the core builds with zero warnings at `latest-recommended`.
A27. [test, high] Every new public type and member is XML-documented with CS1591 an error, and the `## PNG` section of `src/Darkraise/Imaging/README.md` holds a sample equal to a test's body (gate 8).
A28. [test, high] The file holding the `apngdis` blend carries an origin header naming `apngdis` 2.9 and the owner's attestation, `THIRD-PARTY-NOTICES.md` lists it, and `PortedFileHeaderTests` passes.
A29. [test, high] On every case of `conformance/png` and `conformance/png-apng`, `Identify`'s `FrameCount`, `Animation` and `PixelFormat` equal those `Decode` and `DecodeFrames` return.
A30. [test, neg, high] `CodecRegistry.Decode`, `DecodeToBuffer`, `DecodeRegion` and `DecodeFrames` with a `Frame` at or past an APNG's `FrameCount` throw `ArgumentOutOfRangeException`, not `CodecFaultException`; so does `PngCodec.Decode`.
A31. [test, neg, high] `DfpPreview`, `ClipboardCodec`, `SpineExport`, `ScmlExport`, `ExportService` with `Alpha: true` and `MetadataPolicy.StripAll`, and `TestPng.Encode` write the same bytes before and after the epic for the same input (outputs recorded from `master`, compared by the rule of §6). For an image of more than one row, no buffer request of at least the frame's byte size, other than the fixed 1 MiB `IDAT` staging buffer (`PngCodec.IdatChunkBytes`; owner 2026-12-15: the no-copy intent binds, not the literal wording), reaches `AllocationHook` on the encoding thread in their encodes or in a one-frame `CodecRegistry.Encode`; for `ExportService` the hook is installed inside the `Encode` of a registry codec that wraps `PngCodec`, which also asserts that the sequence it receives reports a count of 1.
A32. [test, high] `AnimationInfo` values with equal loop counts and equal delay lists in different list instances are equal and hash alike, and so are the `ImageInfo` values holding them.
A33. [test, confirmed] A document holding EXIF and XMP exported to PNG with `MetadataPolicy.Preserve` through `ExportService` on Linux writes `eXIf` with orientation 1 and the XMP `iTXt`, with no `export.metadata-not-carried` warning unless it also holds IPTC.

## Riskiest assumption

That libpng-apng plus our `apng_reference.c` compositor is a trustworthy oracle: the compositor is written in this
epic, so a misreading of the APNG rules shared by it and the C# decoder would pass every row. Evidence:
`libpng-1.6.48-apng.patch.gz` is published (APNG project, SourceForge, listing read 2026-12-02); the blend rule is
`apngdis` 2.9's. Mitigation: the `apngdis` 2.9 binary, an independent reader and compositor, cross-checks every case of
8 bits or less (Decision 6), and A6's hand-computed pixels cover 16-bit `OVER`. That `apngdis` 2.9 builds on the pool,
reads every colour type and depth of 8 bits or less, and agrees with `apng_reference` on the whole 8-bit matrix is
unverified — the plan's first task verifies it: it builds both references, generates the corpus and runs the
cross-check before the decoder is written; a disagreement is resolved against the PNG Third Edition's text before any
C# is built on it.

A second risk, not fatal: R4 for the automatic encode, whose analysis pass reads every pixel before compressing;
`png.encode.auto` measures it, ungated as every M2 row is.

## Critic findings

Architecture critic, one round (`.dforge/critic-2026-12-02-png-apng-design-report.md`).

- [High] The Pillow cross-check composites differently and could not serve as the oracle — fixed: Decision 6 uses the
  `apngdis` 2.9 binary for every case of 8 bits or less, 16-bit `OVER` by A6's hand cases; Riskiest assumption.
- [High] Checking `fdAT` CRCs in the walk contradicts A4 and lets `Identify` and `Decode` disagree — fixed: the walk
  reads only `fdAT` sequence numbers, `fdAT` CRCs are checked at inflate as `IDAT`'s are (Decision 9, §3), A29.
- [High] Removing the 16 MiB constant left chunk bodies allocated uncapped — fixed: Decision 12 charges the stored
  length before allocation and never allocates a non-XMP `iTXt`; A8.
- [High] Forced-form streaming contradicted the chunk order and A14 — fixed: only the input's own form streams, every
  other form is checked over all frames first (§5); A14. Superseded by review rulings R8 and R15 (§5 Buffering).
- [High] Default-option encoders in DontStarve and the RGBA-only test reader would break unlisted tests — fixed:
  Decision 10 forces the current form in all five in-repo callers; §7; A31.
- [Medium] Automatic encode copies every frame uncapped — answered: the cost is documented on `PngEncoderOptions` and
  avoided by forcing a form, which every in-repo caller does (Decision 10, §5); no cap, since a capped fallback would
  make the output depend on frame sizes. Superseded by review rulings R8 and R15 (§5 Buffering).
- [Medium] The raw-size sum refused `Identify` and frame 0 of long animations — fixed: per-call cumulative check
  (§3 Memory), A8.
- [Medium] Codec `ArgumentException`s reach registry callers as `CodecFaultException` — fixed for frame indices: the
  registry refuses them itself (§2.2, A30); encode option errors stay wrapped as for every codec, A14 tests the codec.
- [Medium] The default `DecodeFrames` loop had no user — fixed: dropped; the default delivers frame 0 or throws (§2.2,
  A19).
- [Medium] `png-encode` did not prove every form, nor metadata through libpng — fixed: sources, guard test and libpng
  metadata check (§6, A12).
- [Medium] Decision 10 left `ForceOpaque` unstated — fixed: it stays (Decision 10), A22.
- [Medium] The fallback warning carried no detail and partial delivery was unstated — fixed: Decision 9, §2.2, A3;
  inflate failures stay errors, with the reason given in Decision 9.
- [Medium] The fuzz target skipped `Decode(Frame = N)` and Identify agreement — fixed: §4, A20.
- [Nit] Adam7 buffer missing from the memory check — fixed: §3 Memory.
- [Nit] "Distinct colours" unclear — fixed: (R, G, B, A) tuples (§5).
- [Nit] `AnimationInfo` equality by reference — fixed: value equality over delays (§2.2), A32.
- [Nit] APNG canvases lost the BGRA sink offer — fixed: §3 Output.
- [Nit] No APNG compositing bench row; the export never attaches ICC — answered: Decision 13 leaves the row to M13;
  the ICC export gap is already deferred (JPEG register #4, closeout register #27).

## Review rulings

Fable, spec review round 1 (`.dforge/spec-review-2026-12-02-png-apng-design-1-report.md`): 26 rulings, all applied;
one item for the owner (Decision 15, A33).

- R1: reference pins in `conformance/png-apng/source.json` and `png-encode/source.json` (Decision 6).
- R2: `apngdis` cross-check extended to 16-bit `SOURCE` and binary-alpha `OVER` cases on the high byte (Decision 6).
- R3: an `acTL` of `num_frames` 1 is a one-frame animation (Decision 7, §6, A5).
- R4: Decision 8 upheld.
- R5, R6: Decision 9 upheld; frame-count wording fixed; `fdAT` CRCs at inflate (Decision 9, A3).
- R7, R22: closed defect grammar, chunk lengths, field ranges, frame-list bound, `Array.MaxLength`, per-frame segment
  records (§3, A8).
- R8, R15: multi-frame encodes copy and check before writing; a one-frame collection encodes in place (§5 Buffering,
  A14, A31).
- R9, R10: `TestPng.Encode` forces `Rgba` (Decision 10, §7, A31).
- R11: `ExifOrientation.cs` holds `Read` and `Stamp`, joins both fuzz targets; every frame header carries orientation
  (Decision 11, A16, A21).
- R12: the metadata charging rule is documented on `PngCodec` and in the README (Decision 12).
- R13, R14, R16: Decisions 13 and 14 upheld; `BenchRowsTests.IndependentEncodeLength` forces the same options.
- R17, R18: `IFrameSink` completion rule, null-sink default, null `FrameCount` in the registry, `AnimationInfo`
  init-style with integer delay rounding (§2.2, A7, A19, A32).
- R19: entry-point rule above A1; A2 and A21 name theirs.
- R20, R21: `png-apng` manifest guard (§6, A2); `png-encode` hashes checked across legs before pinning (§6, A12).
- R23: the four shared fuzz files stay unchanged, or every listing target gets a campaign (§4).
- R24: the first task defined, with its exit rule and where it runs (§10).
- R25: six inconsistencies fixed (§5, Decision 10, A22, Decision 9, §4, §10).
- R26: comments on A21-A23 passed to the owner at the spec review.
- Medium findings applied: fuzz selector split and worst-case seed (§4, A20); public corpus reasoning (§6); mixed frame
  formats and forced depth (§5, A14); AOT format checks (§8, A25); named test changes (§7); line reference and
  `CodecCapabilities.cs` wording (§3, §4); A11, A16 and §2.2 wording; delay truncation and encoder token checks (§5);
  `png-encode` size cap (§6).

Fable, spec review round 2 (`.dforge/spec-review-2026-12-02-png-apng-design-2-report.md`): the three High findings of
round 1 are closed, no new Blocker or High; 4 Medium and 4 Nit applied.

- F1-F3 closed: §5 Buffering, Decision 10 and Decision 15 hold; Decision 15 stays with the owner (A33).
- `FrameGuard` count forwarding defined; A17 checks a three-frame iterator is enumerated once (§5).
- A31 measured on the encoding thread, through a wrapping codec for `ExportService`, and limited to `StripAll`.
- Decision 15's "no" answer carried through §7, A22 and A33.
- A14 and A17 name both sequence shapes, the empty sequence and the over-yielding sequence; Decision 10 and the
  critic lines corrected; the `JpegExifOrientation` references named in §7.

Spec review (owner, 2026-12-02): A21, A22, A23 and A33 confirmed with the recommended answers (rotate by EXIF
orientation; RGB export with alpha off; fall back to the still image; PNG exports with Preserve carry EXIF and XMP); no
early CI run; finish by local merge into `master`; in place in the imaging home worktree; approved to run unattended.
