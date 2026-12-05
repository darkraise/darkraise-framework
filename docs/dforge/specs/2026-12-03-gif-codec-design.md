# GIF codec — design

**Written 2026-12-03.** M2 epic #3 of the portable media stack
(`docs/dforge/specs/2026-11-24-portable-media-stack-design.md`: R18 GIF decode — every frame, disposal, transparency,
timing — and encode — palette quantization and dithering choices; R2 untrusted input, R3 fuzz, R4 speed, R5
conformance, R7 documentation). darkraise-framework at `f11061a61` (`master`, branch `feat/gif-codec`).

**Execution strategy:** sequential — inline execution

**Depth:** full — risk

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-12-03).

1. **Process.** "Full dforge flow (Recommended)".
2. **Oracle (the approach).** Asked which reference the generated corpus is checked against: libnsgif + giflib, giflib
   plus a compositor of ours (the PNG pattern), or hand-computed pixels only. Answer: **"libnsgif + giflib
   (Recommended)"**: libnsgif, NetSurf's browser GIF decoder (MIT), gives the composited frames with disposal and
   transparency as a browser applies them; giflib 5.2.2 (MIT) independently checks each frame's raw LZW and interlace
   output. Both are built from pinned sources; no compositor of ours is in the oracle.
3. **Damaged input.** Asked: browser-like recovery, recover truncation only, or strict. Answer: **"Browser-like
   recovery (Recommended)"**: a frame cut off by the end of the file keeps the pixels decoded so far and later frames are
   dropped; early-ending or corrupt LZW data leaves the rest of that frame's region unchanged and decoding continues;
   each case adds one `gif.*` warning, which the editor maps to `RecoveredCorruptData` (`DocumentManager.Open.cs:505-506`);
   `Identify` runs the same block walk, so the frame count always matches the decode (§3).
4. **Encoder scope.** Asked: choices plus frame optimisation, choices only, or minimal. Answer: **"Choices + frame
   optimisation (Recommended)"**: quantizer (median cut, Wu), dither (none, Floyd–Steinberg, ordered 8×8 Bayer), maximum
   colours (2-256), loop count, per-frame or global palette; frames of at most the colour budget written exactly with no
   quantization; later frames cropped to the changed region, unchanged pixels transparent where the palette allows (§5).
5. **Metadata.** Asked: XMP + ICC read and write, read only, or none. Answer: **"XMP + ICC, read and write
   (Recommended)"**: decode reports both, charged against `MaxMetadataBytes`; encode writes both, so an export with
   `MetadataPolicy.Preserve` carries XMP; EXIF and IPTC get the existing not-carried warning; comment extensions are
   skipped.
6. **Export dialog.** Asked whether the editor's Export As GIF pane gains the new choices here, which needs a UI
   profile and a Windows proof. Answer: **"API only, dialog later (Recommended)"**: the pane keeps its Dither checkbox,
   mapped to Floyd–Steinberg or none; the dialog work is row 4 of `docs/dforge/registers/2026-12-03-gif-codec.md`,
   deferred to a later UI epic. The epic has no UI part.

At the spec review (2026-12-03): **A32** "Follow browsers (Recommended)"; early CI "No early run (Recommended)";
worktree "Work in place on a new branch"; approval "Approve and run unattended".

Early CI: none

Finish: keep

Worktree: in-place

The Finish line follows `CLAUDE.md`'s standing rule (end of a plan: commit locally, keep the branch, no merge or push
unless told).

Rulings made while writing, not asked (the critic and Fable check them):

7. **libnsgif decides where GIF89a and browsers diverge.** The decoder follows libnsgif on every row of this closed
   list, and the plan's first task records libnsgif's behaviour for each in the corpus README before any C# is written,
   reading libnsgif's source for every place it departs from the stream's declared values as well as probing the rows.
   Each row has an expected answer (unverified until the first task runs); a row where libnsgif differs stops the first
   task for the owner (§10):
   (a) dispose-to-background (2): always clears the region to transparent, as browsers do (owner, A32: any case
   where libnsgif uses the background colour is `excluded` with a hand-computed test); (b) restore-to-previous (3) on the first frame: restores the starting transparent canvas; disposal 4: read as 3;
   disposal values 5-7: treated as none (ruled 2026-12-04, following libnsgif);
   (c) a logical screen with a zero side, or of a size libnsgif special-cases: the canvas the first frame's extent
   settles; (d1) a first frame partly or wholly outside the logical screen, and every frame of an `87a` file whose first
   frame is not the screen: the canvas grows to cover the first frame; (d2) a later frame outside the canvas: clipped;
   (d3) a frame with a zero side: draws nothing; (e) a frame with no colour table (no local and no global): libnsgif's
   default table; (f) a pixel index or a transparent index past the colour table's size: libnsgif's rule, silent;
   (g) an LZW minimum code size: valid 1-8 (`LzwDecoder.cs:30-31`; the shared codec primitives spec fixes "1-8 for GIF
   decode", `2026-11-28-shared-codec-primitives-design.md:180`), anything else `gif.corrupt-frame-data`, and a value
   libnsgif decodes outside 1-8 is listed in `source.json` `excluded`; a value of 12 or more (where libnsgif drops that
   frame and every later one) is excluded like 0 and 9-11, and code size 1 is read by `LzwDecoder` as is and excluded,
   because libnsgif and giflib disagree there; the generator writes no case at code size 1 (ruled 2026-12-04); (h) an LZW stream that ends before the region is
   full or holds an invalid code: the rest of the region left as it was, `gif.corrupt-frame-data`; data past the end
   code or past the region: ignored, silent; (i) a version other than `87a` or `89a`: accepted, as libnsgif and giflib accept any
   two bytes after `GIF8`, silently (ruled 2026-12-04); (j) an unknown block introducer: the walk stops there, `gif.unknown-block`;
   (k) the NETSCAPE2.0 and ANIMEXTS1.0 loop field: plays `n + 1` times for a count `n` of 1 or more (Decision 8), and
   what libnsgif's `loop_max` field means; (l) graphic control extensions before an image: each one updates a pending state (delay and
   disposal replaced; the transparent index set when its flag is set, kept when it is clear) that the next image takes;
   plain-text and every other extension neither consume nor reset it; one after the last image is dropped (ruled
   2026-12-04, following libnsgif); (m) where the input can end (the four points of §3 Errors, and whether the bytes of a final
   partial sub-block are decoded): as §3 Errors states.
   A row's record may be conditional (for (a), keyed on the disposed frame's transparency flag and on whether a global
   table exists), and the decoder implements the record as written, so A1 compares with libnsgif at zero tolerance. A
   case where the decoder deliberately differs from libnsgif (by an owner ruling, or because libnsgif refuses a file
   Decision 3 recovers) goes in `source.json` `excluded` with its reason, gets a hand-computed unit test and a register
   row, as the PNG epic's exclusions do (`conformance/README.md:58-59`); no new manifest field is added. Rows (g), (h)
   (early end or invalid code) and (j) warn with the codes of §2, and so do the truncations of row (m); every other
   recovery of this list is silent, as browsers show them silently.
8. **Loop count.** `AnimationInfo.LoopCount` is the number of times the animation plays, 0 meaning forever. No loop
   extension maps to 1; a NETSCAPE2.0 count of 0 maps to 0; a count `n` of 1 or more maps to `n + 1`, because the count
   is the number of repetitions after the first play. The meaning is fixed by the shared contract (`AnimationInfo.cs:13`,
   "the number of times the animation plays"; PNG spec §2.2), so a GIF copied to APNG plays as often; that browsers and
   libnsgif play `n + 1` times is row (k) of Decision 7, recorded by the first task (Fable ruling).
   The encoder writes the inverse: `LoopCount` 1 writes no loop extension, 0 writes count 0, `k` of 2 or more writes
   `k - 1`; `k - 1` over 65,535 is refused.
9. **Delays are reported as stored.** A frame's delay is its graphic control extension's centiseconds × 10 ms (zero
   when the frame has none). Browsers raise delays of 0 and 1 cs to 10 cs when they play; the codec does not, and its
   XML doc says so, so a caller that plays or converts frames applies its own floor. The encoder keeps today's rule:
   `EncodeFrame.Delay` truncated to whole centiseconds, 0 to 65,535 (`GifCodec.cs:80-82`); `FrameDelays` in the export
   service keeps its 2 cs floor.
10. **Canvas format.** Every frame is delivered as `Rgba8` at the canvas size the walk settles (the logical screen,
    or as rows (c) and (d1) of Decision 7 settle it); the canvas starts transparent
    black (all samples zero); a transparent pixel is (0, 0, 0, 0). `ImageInfo.PixelFormat` is `Rgba8` and
    `BitsPerSample` 8 (frames may have tables of different sizes, so the index depth has no single value). A file of one frame is a still: `FrameCount` 1, `Animation` null, delivered with delay zero, as a
    still PNG is. A file of two or more frames sets `Animation`.
11. **Encoder options replace the old ones.** `GifEncoderOptions.LoopForever` (bool) becomes `LoopCount` (int, default
    0 = forever) and `Dither` (bool) becomes `Dither` (`GifDither`, default `None`), with no compatibility shim; the
    in-repo callers (`ExportService.cs:204`, the GIF tests, `GifWicParityTests`, `WicDecodeCodecTests`,
    `CodecArchitectureAcceptanceTests` on Windows and its portable twin `tests/Darkraise.Tests/Imaging/Codecs/
    CodecArchitectureAcceptanceTests.cs:1113`, and `tests/Darkraise.AotTests/Modules/CodecChecks.cs:232`) are updated. `ExportService` maps `GifOptions.Dither` to
    `FloydSteinberg` or `None` and `LoopForever = false` to `LoopCount = 1`. `GifQuantizer` and `GifIndexed` become
    internal: quantization is reached through `GifEncoderOptions`. R7 keeps the public API unchanged in kind within a
    minor version; no released version holds this API (tags `v1.0.0` and `v1.0.1` have no `GifEncoderOptions.cs`, checked
    2026-12-03), so the change ships in the next release unbroken. A search of `darkcloud` and `doment` found no caller;
    the modder and darkfoto checkouts are not on this host, so their use is unverified (the plan's inventory notes it).
12. **Windows routing.** With `GifCodec` decoding, `AddWindowsCodecs` skips `WicGifCodec` by its existing rule (a codec
    of the same format id that can do everything it can, `WindowsCodecs.cs:22-27`), so Windows decodes GIF through the
    portable codec; `WicGifCodec` stays public for a host that adds it above `CodecPriority.Default`. The Windows tests
    that assert WIC routing for GIF (`WicDecodeCodecTests.cs:163`, `CodecArchitectureAcceptanceTests.cs:275-284`) assert
    the portable routing instead. `GifWicParityTests` decodes through `WicDecoder` and compares WIC with the source pixels
    (`GifWicParityTests.cs:59-76`); it keeps that and gains an assertion that `GifCodec`'s frame 0 equals WIC's. The XML
    doc of `AddWindowsCodecs` (`WindowsCodecs.cs:9-15`) and principle 1a of the repository's `CLAUDE.md` stop saying WIC
    decodes GIF.
13. **Benchmarks.** Two rows, `compare` `exact`, bar 2.0, not gated: `gif.decode` (libnsgif, every frame composited;
    R4 names giflib, but giflib has no compositor, and R4 asks for the same work on both sides) and
    `gif.encode` (giflib's `EGifSpew` of the same frames with a palette of their exact colours; both sides' outputs are
    decoded and checksummed, so palette order does not matter). The corpus `benchmark.gif` is derived from the 24
    `benchmark.png` photographs, each encoded by the managed encoder with Wu at 256 colours and no dither, so every
    frame fits the exact path of §5 on both sides, plus animations so both rows run compositing and frame optimisation:
    three pans of 8 frames, each a 384×384 window moving across the centre 512×512 crop of one photograph that was
    first reduced to 256 colours (Wu, no dither), so every composited frame holds at most 256 colours and giflib can
    write each with one exact table; and one generated sprite animation of 60 frames over a static background
    (disposals 1 and 2, sub-region frames). Each has its own `derivedFrom`. A file's checksum covers all of its frames
    in order, as the PNG rows' checksum covers a list of images (`Checksum.cs`). Quantization itself has no native row: no native encoder produces the
    same palette, and `exact` is the only compare mode (`tests/Darkraise.Benchmarks/README.md:120`).
14. **Ported code.** The decoder and the Bayer matrix are written from their specifications. Wu's quantizer is
    published in Graphics Gems II (1991, "Efficient Statistical Computations for Optimal Color Quantization") with its C
    implementation, and an implementation with the 33-cube moment tables and the cut search has that code's structure,
    so the file holding it carries an origin header naming the gem, its published C code and the owner's attestation,
    and `THIRD-PARTY-NOTICES.md` gains an entry (R6, A38; Fable ruling). libnsgif and giflib are reference tools, which
    the notices file does not list (libpng is not listed either).

## 1. Scope

In:

- **Decode (R18):** GIF87a and GIF89a (other version bytes decode the same way, Decision 7 (i)); global and local colour tables; interlaced and sequential images; every frame
  composited with its disposal (§3); transparency; delays; loop count; recovery from damage (Decision 3); XMP and ICC.
- **Identify:** size, format, frame count, loop count and delays, XMP and ICC, and the structural warnings, reading
  block headers, sub-block length bytes and the metadata it keeps, no LZW payload.
- **Encode (R18):** options of Decision 4 (§5); XMP and ICC written; `Rgba8` input added beside `Bgra8`.
- **Untrusted input:** M2 register #15 (§4).
- **Programme duties:** the `conformance/gif` decode corpus and the `conformance/gif-encode` corpus (R5), a `gif-decode`
  fuzz target (R3), two benchmark rows (R4), NativeAOT checks, documentation (R7).

Out:

- The export dialog (Decision 6); interlaced encoding; GIF87a output (always `GIF89a`); comment and plain-text
  extensions on encode; EXIF and IPTC (GIF has no standard carrier); `DecodeRequest.TargetSize` (ignored, as PNG does);
  raw (uncomposited) frame access; a decode-side delay floor (Decision 9); dithering of the alpha channel (alpha stays a
  threshold at 128, as today, `GifQuantizer.cs:15-16`).

## 2. Public API

`Darkraise.Imaging.Codecs.Gif.GifCodec`, stateless and safe to call concurrently:

- `Capabilities`: `Decode | Encode | MultiFrameDecode | MultiFrameEncode`. `MetadataSupport`: `IccProfile | Xmp`.
- `EncodeFormats`: `Bgra8`, `Rgba8`. `Sniff` unchanged (`GIF8`, 4 bytes); the decoder accepts any version bytes after `GIF8`
  (Decision 7 (i)) and never throws `UnsupportedFormatException`. Like PNG, the decoder offers an `IFormatChoosingSink` `Bgra8`
  beside its `Rgba8` canvas, so a BGRA consumer pays no conversion.
- `Identify`, `Decode` and `DecodeFrames` implement the shared contract of the PNG epic
  (`docs/dforge/specs/2026-12-02-png-apng-design.md` §2.2): `Decode` with `Frame` = N returns composited frame N;
  `DecodeFrames` delivers frames `request.Frame` onwards, each composited and cropped to `Region`; a frame index at or
  past `FrameCount` is `ArgumentOutOfRangeException`. `Identify` always reports `FrameCount` (never null).
- `GifEncoderOptions` (a record, `init` properties), replacing `LoopForever` and the bool `Dither` (Decision 11):
  - `Quantizer` (`GifQuantizer` is internal, so the enum is `GifQuantizerKind`: `MedianCut` 0, the default, today's
    algorithm; `Wu` 1);
  - `Dither` (`GifDither`: `None` 0, the default; `FloydSteinberg` 1, today's diffusion; `Ordered` 2, 8×8 Bayer);
  - `MaxColors` (`int`, 2-256, default 256; it counts the transparent entry when a frame needs one);
  - `LoopCount` (`int`, default 0 = forever; Decision 8);
  - `Palette` (`GifPaletteMode`: `Local` 0, the default, one table per frame; `Global` 1, one table for every frame).
  An out-of-range value or an undefined enum value throws `ArgumentOutOfRangeException` from the `init` accessor.
- Warning codes (Decision 3): `gif.truncated` (the input ends inside a block, so the frame being read keeps what was
  decoded and no later frame exists), `gif.corrupt-frame-data` (a frame's LZW data holds an invalid code, has an
  invalid minimum code size, or ends before the region is full; the message names the frame index and the byte
  offset of its image descriptor) and `gif.unknown-block` (an unknown block introducer, at whose offset the walk stops
  as at a trailer). An input that ends after a complete block, with no trailer, is complete and gets no warning.
  `gif.truncated` and `gif.unknown-block` are structural: the walk finds them, so `Identify` and every decode report
  them. `gif.corrupt-frame-data` is found only when a frame is decoded, so a decode reports it for the frames it
  decoded and `Identify` never does.

## 3. Decoder

**Block walk.** `GifBlockReader` (internal) reads the header and logical screen descriptor, then blocks until the
trailer: an image descriptor (with its local table and LZW minimum code size, then its data sub-blocks), a graphic
control extension (its fields apply to the next image, merged with any earlier one before it, Decision 7 (l)), an application extension (NETSCAPE2.0 or ANIMEXTS1.0 loop, `XMP
DataXMP`, `ICCRGBG1012`; others skipped), and any other extension skipped by its sub-blocks. For each frame it records
the descriptor's offset, its region, interlace flag, table location, disposal, transparent index, delay and the offset
of its first data sub-block; it reads data sub-blocks' length bytes only. The walk is the one source of frame count,
animation and structural warnings for `Identify` and every decode, so they agree.

**Frames.** A frame's LZW data is fed sub-block by sub-block to `LzwDecoder` (`LzwOptions.Gif(minimumCodeSize)`, after
the minimum code size is checked, §4), which keeps its state between calls (`LzwDecoder.cs:5-6`). Indices fill the
region row by row, in interlace order (rows 0, 8, ... ; 4, 12, ... ; 2, 6, ... ; 1, 3, ...) when the flag is set;
output past the region is discarded and the frame's remaining sub-blocks are skipped. Each index is drawn on the
canvas unless it is the transparent index; a pixel outside the logical screen is dropped (Decision 7 (d)).

**Compositing.** Before frame `i` is drawn, frame `i - 1`'s disposal is applied: none (0, 1) leaves the canvas;
background (2) clears frame `i - 1`'s region (clipped) to the value of Decision 7 (a); previous (3, and 4, which is read as 3) restores
the region from the copy taken before frame `i - 1` was drawn, frame 0 included (its copy is the starting transparent
canvas). The copy is the region only, taken only for a frame whose disposal is 3 or 4; disposals 5-7 are none.

**Output.** `Decode(Frame = N)` decodes and composites frames 0..N and delivers frame N. `DecodeFrames` composites
every frame once and delivers each from `request.Frame` on. A frame cut off by `gif.truncated` is delivered with the
pixels drawn so far; a frame with `gif.corrupt-frame-data` keeps the rest of its region as it was.

**Metadata.** An `XMP DataXMP` packet is the raw bytes from after the application identifier to the block terminator,
the sub-block length bytes included (the XMP specification part 3 writes the packet unblocked and lets its bytes read
as lengths), with the magic trailer (257 bytes, 0x01 then 0xFF down to 0x00, before the block terminator) removed when it is present and nothing removed otherwise. An
`ICCRGBG1012` profile is the concatenation of its sub-blocks' payloads.

**Errors.** `MalformedFileException` for: not a GIF header, a header or logical screen descriptor cut off, or a walk
that ends with no frame, whatever ended it (the trailer, the end of input, an unknown block, or a first image cut off
inside its local table or followed by fewer than three bytes). Everything else is recovered (Decision 3), by this closed list of where the input can end
(row (m) of Decision 7: each point is recorded from libnsgif and changed to match it before the decoder is written): inside an extension (graphic control, application, metadata or other), the extension
is dropped (partial metadata is not kept, and was charged only for what was read), except that a NETSCAPE2.0 or
ANIMEXTS1.0 block whose first sub-block (length 3, id 1, two count bytes) is complete keeps its loop count; after an image descriptor but inside
its local table, the frame does not exist; after the local table, when fewer than three bytes follow it (the code size byte, the first
sub-block's length byte and one byte after it), the frame does not exist and the pending graphic control state is
dropped; inside its data sub-blocks, the frame keeps what its complete sub-blocks decoded (the bytes of a final partial
sub-block are not decoded). Each gives one
`gif.truncated`, which ends the walk.

## 4. Untrusted input (R2, gate 7, M2 register #15)

- **Caps before allocation:** the logical screen (`CheckImage`) before the canvas; each frame's descriptor size
  (`CheckImage`) before it is decoded; the frame count (`MaxFrames`: the walk refuses the file with
  `ImageLimitExceededException` when it meets frame `MaxFrames + 1`, and grows its frame list as frames are met, never
  from a declared count); per decode call, against `MaxDecompressedBytes`, the canvas bytes plus one copy the size of
  the largest disposal-3 (or disposal-4) region among the frames the call decodes (only one copy is live at a time), charged once
  before the canvas is allocated, then each decoded frame's descriptor area (width × height bytes of indices),
  charged cumulatively before that frame is decoded; a canvas or copy past `Array.MaxLength` bytes is
  `ImageLimitExceededException` too, whatever the limits say; the first `XMP DataXMP` and the first `ICCRGBG1012` together against `MaxMetadataBytes`,
  charged sub-block by sub-block before the buffer grows (a later duplicate is skipped and costs nothing); the input
  through the registry (`MaxInputBytes`). The only buffers sized by the file are the canvas, the region copies, one
  row of the frame's width and the kept metadata.
- **LZW minimum code size (register #15):** checked before `LzwDecoder` is constructed; a value outside the range
  Decision 7 (g) settles (never outside 1-8, the decoder's own range, `LzwDecoder.cs:30-31`) is
  `gif.corrupt-frame-data` for that frame, whose region stays as it was; `ArgumentOutOfRangeException` never escapes.
- **Cancellation:** the walk checks the token whenever it has covered 1 MiB of input since the last check (read or
  skipped) and at least every 4,096 blocks; metadata assembly every 64 KiB; each frame's LZW decode every 256 region
  rows and every 1 MiB of data fed or replayed, since data that draws no row (clear codes alone) reaches no row check;
  compositing once per frame and every 256 rows of a disposal. The encoder checks it every 256 rows while it
  thresholds, diffs, quantizes and dithers, before each split or cut of the palette reduction, and once per frame
  before LZW, as today (`GifCodecTests.cs:313-329` pins
  the bytes of a one-frame encode cancelled there).
- **Stale doc, not edited:** `ImageInfo.Warnings` says `Identify` returns none (`ImageInfo.cs:50`), already untrue for
  PNG (`PngCodec.cs:99, 525`). Correcting it changes a file `png-decode` and `jpeg-decode` list, which would cost two
  campaigns, so it goes to a register row for the next epic that touches `ImageInfo.cs`.
- **Typed failures:** malformed input fails only with `MalformedFileException`, `UnsupportedFormatException` or
  `ImageLimitExceededException`.
- **Fuzz target** `gif-decode` (asset `fuzz.gif-decode`, `tests/Darkraise.Imaging.Testing/Fuzzing/GifDecodeTarget.cs`,
  registered in `FuzzTargets.cs`): `Identify`, then, by a selector byte, `DecodeFrames` over every frame or `Decode` of
  one frame, under limits of the `png-decode` target's size (`PngDecodeTarget.cs:137-145`), starting from its
  `MaxFrames` 16 (lowered there from 64 because the slowest input passed 2 seconds, `:68-70`); seeds are
  the `conformance/gif` cases. Its oracle fails an input whose decode reports a `FrameCount`, `Animation` or
  `PixelFormat` different from `Identify`'s, or whose per-frame sink sees a contract violation. A GIF frame is always
  delivered at canvas size, so the plan derives `FuzzBudgets` for the frame loop, finds the slowest input the limits
  admit by measurement (not by a guessed shape), adds it as a seed, and lowers the target's limits until its
  instrumented run takes under 2 seconds; the limits it settles are the target's. The shared fuzz
  files (`FuzzTarget.cs`, `FuzzOracle.cs`, `ContractSink.cs`, `FuzzVerdict.cs`) stay unchanged, as do
  `IImageCodec.cs`, `ImageInfo.cs`, `DecodeLimits.cs` and `LzwDecoder.cs`, so gate 4 needs one 61-minute campaign:
  `gif-decode` on the final code. If the plan must change a file another target lists, it counts and runs a campaign
  for each such target.

## 5. Encoder

**Thresholding.** A pixel with alpha below 128 is transparent; any other pixel is its opaque RGB colour (today's rule).
Call the thresholded frame `T_k`.

**Copies.** The caller may reuse a frame's buffer once the encoder pulls the next frame (`EncodeFrame.cs:6`), so the
encoder never keeps a caller's buffer past that point: `Local` mode keeps owned pooled thresholded copies of
`T_{k-1}`, `T_k` and the lookahead frame `T_{k+1}` (three canvas-sized frames of 4 bytes per pixel), and `Global`
mode copies every frame (below). Both costs are documented on `GifEncoderOptions`. Arithmetic is integer, or scalar
`float` with no vector path, in the quantizers and dithers, so the pinned hashes of §6 hold on every leg and SIMD
width.

**Palette per frame (`Local`).** Frame `k` encodes the pixels of its region (below) that it must draw. When those
pixels hold at most `MaxColors` colours, counting one transparent entry when the frame needs one (it has a transparent
pixel to draw, an unchanged pixel to skip, or disposal 2), the palette is exactly those colours and nothing is dithered
(the exact path). When skipping unchanged pixels is the only reason for the transparent entry and that entry would
push the frame off the exact path, the unchanged pixels are drawn instead of skipped; likewise the last frame's
loop-restart disposal (below) is dropped when its transparent entry would cost the exact path. A clearing frame whose
drawn pixels hold exactly `MaxColors` colours needs its entry and is quantized. Otherwise the chosen quantizer reduces them to `MaxColors` entries (one fewer when a transparent entry is
needed) and the chosen dither maps each pixel; with `None`, each pixel takes its quantizer's assignment (its box's
entry, as median cut does today, `GifQuantizer.cs:91-97`, and as Wu's boxes give). Table order, as today (`GifQuantizer.cs:62-80`): on the exact path the
colours in order of first appearance in raster order; quantized, the quantizer's box order (today's for median cut);
the transparent entry last in both. The table is written at the next power of two of at least 2 entries, padded with
black; the LZW minimum code size is `max(2, bits)`, as today.

**Global palette (`Global`).** One table, built from every frame's drawn pixels by the same rules over their union
(the histogram counts each colour summed over every frame),
is written as the global table and no frame has a local one. The header needs it, so a `Global` encode copies every
frame into pooled memory as it is pulled before writing the first byte (the cost, the sum of the frames' sizes, is
documented on `GifEncoderOptions`, as PNG documents its multi-frame copy).

**Dithers.** `FloydSteinberg` is today's diffusion (`GifQuantizer.cs` `Diffuse`). `Ordered` scales with the palette:
for a table of `n` colours, `L = max(2, floor(cbrt(n)))` levels and spacing `s = 255 / (L - 1)` (integer division); it
adds to each RGB channel `((2 × B(x mod 8, y mod 8) - 63) × s) / 128` (integer division, truncating), where `B` is the
standard 8×8 Bayer matrix of values 0-63 and `x`, `y` are canvas coordinates, clamps to 0-255 and takes the nearest
palette entry (so ±25 levels at 256 colours, ±125 at 16 or 2). No dither touches a transparent or skipped
pixel, and error is never diffused into one.

**Frame optimisation** (always on). Frame 0 covers the logical screen. Frame `k > 0` covers the bounding box of the
pixels where `T_k` differs from `T_{k-1}`, a 1×1 region at (0, 0) when none differ; inside it, a pixel equal in
`T_{k-1}` is written as the transparent index (it shows the previous frame's decoded colour), every other pixel is
drawn. Frames use disposal 1 (none), except where the next frame needs a pixel cleared: when `T_{k+1}` is transparent
at a pixel where `T_k` is opaque, frame `k` is a clearing frame: its region is the bounding box of the union of the
pixels where `T_k` differs from `T_{k-1}` and the pixels opaque in `T_k` (every pixel opaque on the canvas after it is
drawn), it uses disposal 2, and frame `k + 1` is then encoded against a transparent canvas (its region the bounding
box of its opaque pixels, a 1×1 region at (0, 0) holding the transparent index when it has none). So the encoder holds one
frame of lookahead in `Local` mode: frame `k` is written when frame `k + 1` is pulled or the sequence ends. The last
frame of an animation uses disposal 1, except that in an animation whose frame 0 has a transparent pixel it covers
the whole screen with disposal 2, so a loop restarts on a clear canvas. Every animation frame written with disposal 2
carries the transparency flag and a transparent index (counted against `MaxColors`), so its region clears to
transparent whichever conditional rule Decision 7 (a) records; in `Global` mode the logical screen's background index
is 0. With the exact path on every frame, the decoded frames equal `T_0 .. T_n` exactly.

**Stills.** A one-frame encode has no next frame, so its disposal shows nothing; it is written as today
(`GifCodec.cs:133-150`): full screen, disposal 2, the transparency flag and entry only when a pixel is transparent.
Its palette follows the exact-path rule above, so an image of at most 255 colours writes today's bytes (A31) and an
opaque image of exactly 256 colours is now kept exactly where today reduces it to 255 (`GifQuantizer.cs:20`).

**Animation and order.** Every frame must have frame 0's size and pixel format; a one-frame encode follows
`LoopCount` like any other, as today. Output: `GIF89a`, logical screen descriptor (with the global table in `Global` mode), the
NETSCAPE2.0 loop extension (Decision 8), `ICCRGBG1012` (the profile in sub-blocks of 255), `XMP DataXMP` (the packet
written raw followed by the magic trailer of the XMP specification part 3: 257 bytes, 0x01 then 0xFF down to 0x00,
then the block terminator), then per frame a graphic control
extension (disposal, transparent flag and index, delay) and the image, then the trailer. A raw packet holding a 0x00
byte would end the extension early and turn the rest of the packet into blocks, so `GifCodec.Encode` refuses XMP that
contains 0x00 with `ArgumentException` before writing any byte (UTF-16 and UTF-32 packets always do); `ExportService`
drops such XMP from a GIF export with `export.metadata-not-carried` beside its oversize check
(`ExportService.cs:283-303`), so a `Preserve` export never fails on it.

**Errors.** Options are checked when set (§2). A frame whose format, size or delay is invalid throws `ArgumentException`
when it is pulled, before any of its bytes are written; in `Local` mode earlier frames may already be written, and
because those frames end on block boundaries the partial stream decodes as a shorter animation with no warning, so the
XML doc of `GifCodec.Encode` and the README's GIF section say that the caller must discard the output after an
exception. `Local` mode streams by design (a GIF header holds no frame count); `Global` mode writes nothing on any frame
error. An empty sequence throws `ArgumentException` with nothing written. A frame's `Orientation` is ignored, as today.

## 6. Conformance corpora (R5)

- **`conformance/gif`** (asset `conformance.gif`, gate `commit`, in LFS, at most 2 MiB): files written by
  `tools/conformance/gif_generate.py` (a deterministic Python writer of GIF blocks and its own LZW coder, independent of
  the C# encoder) covering: global and local tables of every size (2 to 256 entries), sequential and interlaced images
  including heights 1-9 (every interlace pass empty or not), every disposal value 0-7 after each other, transparency on
  and off, regions at the screen's edges and 1×1, frames partly and wholly outside the screen, code-size growth to 12
  bits and clear codes mid-stream, a stream with no clear code at its start, `87a` and `89a`, loop counts absent, 0 and
  3, delays 0, 1 and 65,535, XMP blocks with and without the magic trailer, ICC blocks, and one case per row of Decision 7's list and per warning of §2 that
  libnsgif decodes. A manifest guard fails unless each of those groups has a case. References: libnsgif's composited
  frames as one canonical `rgba16` PAM per frame (`references/<id>-<frame>.pam`, each sample `v × 257`, the format
  `PamFile` reads, `PamFile.cs:11-17`); the 2 MiB cap is checked by the generator against the case list with those
  references. A case of several frames carries `frames`, `loopCount` and `delayTicks`, which the generator writes from
  the values it put in the file, mapped by Decisions 8 and 9; the reference tool only checks that libnsgif's loop and
  delay fields agree with them (row (k) records what libnsgif's fields mean). A damaged case carries `warnings`.
  `tools/conformance/gif_reference.c` (libnsgif) writes them; `tools/conformance/gif_check.c` (giflib 5.2.2,
  `DGifSlurp`) decodes each case's raw frame indices independently, and the generator stops unless, on every case
  giflib reads without error, libnsgif's frame `k` equals the colour giflib's index names at every pixel of frame `k`'s
  clipped region whose index is not transparent and names an entry of the frame's table (a frame with no table, row
  (e), and an index past the table, row (f), are skipped, so `gif_check.c` never reads past a table). That check needs
  no compositor: a drawn pixel is the colour of its own
  index whatever the disposals before it did, so the reference pixels come from libnsgif alone. Pins (`url`, `sha256`,
  `licence`, optional `mirror`) live under `sources` in `conformance/gif/source.json`: giflib 5.2.2's release archive,
  and NetSurf's published libnsgif release tarball (`download.netsurf-browser.org/libs/releases/libnsgif-<version>-src.tar.gz`,
  the newest release, 1.0.0 or later, recorded by the first task) with its git tag as `mirror`, never a generated cgit
  snapshot, whose bytes are not stable. Both build with a direct `cc` of their sources, without the NetSurf buildsystem.
  `generate.py` gains the `gif` entry with its build recipe, so `references=gif` generates the corpus and `gif:verify`
  checks it. `conformance_pending.py` maps `gif` to `Codecs/Gif/` by its existing rule; it reads only directories
  with a `manifest.json` (`conformance_pending.py:32`), so `gif-encode`, which has `encode.json`, is not read by it. No public GIF
  suite with reference pixels exists, so the corpus is generated, as `png-apng`'s is.
- **`conformance/gif-encode`** (asset `conformance.gif-encode`, gate `commit`, `encode.json`): sources (1×1, 7×3,
  33×65, a photograph crop, a 2-colour image, a 255-colour and a 256-colour image, a 257-colour image, an image with
  transparent pixels, a three-frame animation that moves a sprite, one whose changed region holds exactly `MaxColors`
  colours (§5's draw-instead-of-skip rule), one that needs clearing (§5) with a fully opaque clearing frame, and a
  source with ICC and XMP, and a 256-colour clearing frame). The cases are a selection, not the full product: quantizer
  × dither × `MaxColors` 2, 16 and 256 on the sources that quantize (the photograph crop and the 257-colour image);
  both palette modes on each animation; the 255, 256 and 257 boundary with the default options; and the clearing,
  draw-instead-of-skip and metadata cases. A guard test fails unless each group is present. At most 400 cases and 4
  MiB, enforced by the generator. The outputs are written, and `references=gif-encode`'s managed decode runs, through a
  `gif-encode-host` .NET host, as `png-encode-host` does for PNG. Each case
  records the SHA-256 of the managed encoder's output (the encoder is all managed code, with no native zlib, so one hash
  holds on every leg); the encode theory re-encodes and compares. `references=gif-encode` decodes every recorded output
  with libnsgif and giflib and fails unless both read it without error, libnsgif's frames equal the managed decoder's,
  every exact-path case decodes to the source's thresholded frames, and the metadata case's XMP and ICC bytes equal the
  source's.

## 7. Registry, engine and existing tests

- `GifCodec` stays in `CodecRegistry.CreateDefault()`; Windows routing follows Decision 12.
- `DocumentManager` opens frame 0 of a GIF on every platform, with the existing `FirstFrameOnly` warning for an
  animation (`DocumentManager.Open.cs:498-503`) and one `RecoveredCorruptData` warning per `gif.*` warning.
- `ExportService` maps `GifOptions` by Decision 11; with `MetadataPolicy.Preserve` it hands XMP to the GIF encoder,
  warns for EXIF and IPTC through its existing `WarnIfMetadataCannotBeCarried`, and drops XMP holding a 0x00 byte from a
  GIF export with `export.metadata-not-carried` (§5, its one metadata edit).
- Tests that assert today's behaviour change with it: `GifCodecTests` (the option names; the full-canvas, disposal 2
  frames of `TwoFrames_DecodeToTheSamePixels_Delays_AndRestoreToBackgroundDisposal`); `GifQuantizerTests` (256 colours
  now kept exactly; the class is internal, reached through `InternalsVisibleTo`); `GifEncodeGoldenTests`, whose
  single-frame goldens stay unchanged and whose multi-frame goldens are re-pinned, each beside a test that decodes the
  new file to the input frames; `shared-codec-primitives.acceptance.cs:997-1053`, an earlier epic's A11 and a second
  copy of the goldens, whose three multi-frame hashes are re-pinned while its single-frame and `lzw-long` goldens still
  prove the LZW move; `CodecRegistryResolutionTests.cs:65` (the default registry no longer fails to detect a GIF);
  `CodecRegistryOperationTests.cs:20` (row `gif` of `KnownButUnclaimed` leaves it); on Windows the tests of Decision 12,
  `RegistryExportTests`, `WicDecodeCodecTests.cs:128-141` (`OnlyFrameZero_Decodes`: the registry now decodes frame 1)
  and `SystemCodecOpenTests.cs:149-163` (a core-only engine now reports `MalformedFileException` for a bare GIF header,
  not `CodecUnavailableException`). `GifTestReader` stays as the tests' independent reader and gains a structure listing
  (frame rectangles, table flags and sizes, transparent index, disposal, raw indices) for the encoder tests.
- Task (3) opens with an inventory of every test that mentions GIF in the three test projects (`Darkraise.Tests`,
  `Darkraise.Win32UI.Tests`, `Darkraise.AotTests`), including those that assert GIF cannot be decoded; any it finds
  beyond this list is added to it, and any outside the imaging folders is a finding for the owner, not an edit of a
  foreign test.

## 8. Benchmarks, NativeAOT, documentation

- **Rows** of Decision 13, with `natives.gif` built from the corpus's pinned libnsgif and giflib, and the corpus
  `benchmark.gif` (register asset `benchmark.gif`, `pathGlob` `benchmark/gif/**`, storage `lfs`, gate `milestone`, each
  file's `derivedFrom` and encoder settings in its `source.json`).
- **NativeAOT:** the `Darkraise.AotTests` codec module checks a GIF `DecodeFrames` of an animation with each disposal,
  and an encode with each quantizer, dither and palette mode round-tripped through the decoder, under `--expect v128` and
  `--expect v128,v256`; `ModuleGuardTests` passes.
- **Documentation:** XML docs on every new public member (CS1591 is an error in `Codecs/`), including the delay rule of
  Decision 9 and the loop mapping of Decision 8; a `## GIF` section in `src/Darkraise/Imaging/README.md` whose sample
  (decode every frame with `DecodeFrames`, encode two frames with `Wu` and `Ordered`) is held by
  `CodecDocumentationTests` (gate 8); the README's codec table and Windows paragraph say GIF decodes portably.

## 9. Testing

Unit tests on hand-built block streams (a `GifStreamBuilder` test helper in `tests/Darkraise.Tests/Imaging/Codecs/Gif/`;
the encoder tests read structure through `GifTestReader`'s listing, §7):
every disposal on hand-computed pixels; interlace order; every warning and its frame and offset; every limit; the
minimum code size check; cancellation at each check point. The `conformance/gif` decode theory and the
`conformance/gif-encode` theory. Encoder tests: the exact path, each quantizer and dither, `MaxColors`, both palette
modes, frame cropping, the clearing lookahead, loop and delay writing, metadata, option errors. Concurrency: one
`GifCodec` decoding 8 files on parallel threads equals serial decodes.

## 10. Plan shape

Suggested cut for dforge:writing-plans: (1) the first task: libnsgif and giflib built from their pins, the record of
Decision 7's list from libnsgif, the generator and the `conformance/gif` corpus with its giflib cross-check, before any
C#. It runs as `generate.py` on the dev host under the memory cap (Fable ruling: no early CI run, by the standing rule
of one CI run per epic; the spec review records the owner's answer). Exit rule: a row of Decision 7 where libnsgif's
behaviour differs from the expected answer stops the task and goes to the owner before the decoder is written; (2) the
block walk, limits, cancellation, frames, compositing, recovery, metadata, `Identify`/`Decode`/`DecodeFrames`; (3) the
test inventory of §7, options, quantizers, dithers, palette modes, frame optimisation, metadata writing, the export
mapping, the `gif-encode` corpus; (4) bench rows, fuzz target, NativeAOT checks, documentation, the Windows dispatch,
gates. The branch merges `master` before its gates (gate 1).

## Acceptance

A statement that names no entry point is tested on `GifCodec`'s own members.

A1. [test, high] Every case of `conformance/gif` decodes through `CodecRegistry.DecodeFrames` to frames equal to libnsgif's at zero tolerance, with libnsgif's frame count, the loop count of Decision 8 and the delays, and the case's warnings; `CodecRegistry.Decode` with `Frame` = N returns the same pixels as the N-th frame of `DecodeFrames`; the manifest guard of §6 passes and the manifest has no `pending` mark.
A2. [test, high] On every case of `conformance/gif`, `Identify`'s `FrameCount`, `Animation`, `PixelFormat`, XMP, ICC and structural warnings (`gif.truncated`, `gif.unknown-block`) equal those `Decode` and `DecodeFrames` return, and `Identify` performs no LZW decoding (an `LzwDecoder` construction counter, or equivalent seam, stays at zero).
A3. [test, high] Each disposal (0-7) after each other, on hand-built frames with and without transparency, gives the pixels of §3 and Decision 7 (a) and (b) computed by hand in the test, including restore-to-previous over a region that a disposal-2 frame cleared.
A4. [test, high] An interlaced image of each height 1 to 9 and of 33 rows decodes to the same pixels as its sequential twin.
A5. [test, high] A file cut off inside frame 3's data decodes to 4 frames, frame 3 holding the rows drawn before the cut and the rest of its region as frame 2 left it, with one `gif.truncated` warning; a file whose frame 2 holds an invalid LZW code decodes every frame, frame 2's region past the code unchanged, with one `gif.corrupt-frame-data` warning naming frame 2 and its descriptor's offset; a file with an unknown block introducer after frame 1 decodes 2 frames with one `gif.unknown-block` warning; a file with no trailer after a complete last frame decodes with no warning.
A6. [test, neg, high] A file whose only image's data is cut off decodes to its partial frame 0 with `gif.truncated`; a file whose walk ends with no frame (no image descriptor, a first image cut off inside its local table, or a first image followed by fewer than three bytes after its table), a truncated logical screen descriptor, or a header not starting `GIF8` fails with `MalformedFileException`; any two version bytes after `GIF8` decode (Decision 7 (i)).
A7. [test, neg, high] An LZW minimum code size of 0, 9, 10, 11, 12 and 255 gives `gif.corrupt-frame-data` for that frame, never `ArgumentOutOfRangeException` or any exception from `LzwDecoder`.
A8. [test, neg, high] A frame count past `MaxFrames`, a logical screen or frame descriptor past `MaxWidth`, `MaxHeight` or `MaxPixels`, a decode whose canvas plus its largest disposal-3 or disposal-4 region copy plus frame areas pass `MaxDecompressedBytes` (a long animation using disposal 3 or 4 on every frame is charged one copy, not one per frame), a canvas past `Array.MaxLength` bytes under raised limits, and XMP plus ICC past `MaxMetadataBytes` each throw `ImageLimitExceededException` before any allocation sized by the offending value (`AllocationHook`); a second XMP block is skipped with no allocation over 1 KiB; `Decode(Frame = 0)` of a 500-frame file whose frames together pass `MaxDecompressedBytes` but whose frame 0 does not succeeds.
A9. [test, neg, high] A token cancelled during the walk (after 1 MiB of input or 4,096 blocks), during metadata assembly, inside frame 2's LZW rows or during a disposal ends the operation with `OperationCanceledException` before the next check point of §4.
A10. [test, neg, high] Every fuzz seed and every damaged case of `conformance/gif` fails, if it fails, only with `MalformedFileException`, `UnsupportedFormatException` or `ImageLimitExceededException`.
A11. [test, high] `DecodeFrames` with `Frame` = 2 delivers frames 2.. only; a frame sink returning null from `BeginFrame(3, …)` ends the decode with only frame 2 written; every row of a frame is written before the next `BeginFrame` call or the return; `Region` crops every delivered frame; a one-frame GIF reports `FrameCount` 1, `Animation` null and is delivered with delay zero.
A12. [test, neg, high] `CodecRegistry.Decode`, `DecodeToBuffer`, `DecodeRegion` and `DecodeFrames` with a `Frame` at or past a GIF's `FrameCount` throw `ArgumentOutOfRangeException`, not `CodecFaultException`; so does `GifCodec.Decode`.
A13. [test, high] The delays of a three-frame animation read back as stored centiseconds × 10 ms, 0 and 1 cs included, with no floor applied.
A14. [test, high] A GIF holding `XMP DataXMP` and `ICCRGBG1012` blocks reports their XMP and ICC bytes exactly, the XMP without its magic trailer; encoding with ICC and XMP and decoding returns both byte-identical; a document holding EXIF and XMP exported to GIF with `MetadataPolicy.Preserve` writes the XMP and warns `export.metadata-not-carried` for the EXIF; an `XMP DataXMP` block without the magic trailer reports its raw bytes, length bytes included.
A15. [test, high] Encoding any frames whose drawn pixels fit `MaxColors`, counting the transparent entry each frame needs (the exact path), with each quantizer, dither and palette mode decodes back to the thresholded input frames exactly; for a 255-colour opaque image the palette holds exactly its colours.
A16. [test, high] A three-frame animation in which a 10×10 sprite moves on a static background writes frames 1 and 2 with regions equal to the bounding box of the changed pixels, unchanged pixels inside as the transparent index, and disposal 1; an animation whose frame 2 makes a pixel transparent that frame 1 drew opaque writes frame 1 as a clearing frame (region: the bounding box of its changed and opaque pixels) with disposal 2 and the transparency flag, also when frame 1 is fully opaque; a sprite moving on a transparent canvas writes no frame other than frame 0 and the last (the loop restart of §5) over the whole screen; both decode to their input frames.
A17. [test, high] `Wu` and `MedianCut` at 256, 16 and 2 colours each reduce a frame of more than 256 colours to at most `MaxColors` entries, counting the transparent entry; `Ordered` and `FloydSteinberg` give deterministic indices that differ from `None` on a gradient and leave every transparent pixel transparent.
A18. [test, high] Over the 24 `benchmark.png` photographs at 256 colours with no dither, the mean squared error of `Wu` is at most that of `MedianCut`; the test carries `Category=Corpus` and runs in gate 6's `corpus=true` dispatch, because `benchmark.png` is a `milestone` asset no push fetches (`register.json:306-317`).
A19. [test, high] `Global` mode writes one global table and no local table, and `Local` mode writes a local table on every frame and no global table; a `Global` encode pulls every frame before writing its first byte.
A20. [test, neg, high] `GifEncoderOptions` refuses `MaxColors` outside 2-256, a negative `LoopCount`, a `LoopCount` over 65,536 and undefined enum values with `ArgumentOutOfRangeException`; `GifCodec.Encode` refuses a frame of another size or format, a frame outside `EncodeFormats`, a negative or over-65,535-cs delay, and an empty sequence with `ArgumentException`, writing nothing for the empty sequence and, in `Global` mode, for any frame error; in `Local` mode a bad frame 3 throws before any byte of frame 3 is written.
A21. [test, high] On a two-frame animation, `LoopCount` 1 writes no loop extension, 0 writes a NETSCAPE2.0 count of 0 and 3 writes a count of 2, and each reads back as the same `LoopCount`.
A22. [test, high] Every case of `conformance/gif-encode` encodes to its recorded SHA-256 on every leg that runs it, and the `references=gif-encode` dispatch passes the checks of §6.
A23. [test, high] One `GifCodec` instance decoding 8 different corpus files (still and animated) on parallel threads returns the same pixels as decoding them one by one.
A24. [test, high] Fuzz target `gif-decode` runs `DecodeFrames` over every frame or `Decode` of one frame by its selector byte, with the `MaxFrames` §4 settles, seeded from `conformance/gif` plus the worst-case seed of §4, whose instrumented run takes under 2 seconds; its oracle fails an input whose decode disagrees with `Identify`; the ledger holds a clean campaign of at least 61 minutes on the epic's final code, and `tools/gates/fuzz_floor.py` prints `fuzz floor: met`.
A25. [test, high] Bench rows `gif.decode` and `gif.encode` run in a `bench=true` dispatch against libnsgif and giflib with `compare` `exact`, and the existing rows still run.
A26. [test, high] `darkraise-aot` runs the GIF `DecodeFrames` check and the encode round-trip checks of §8 under `--expect v128` and `--expect v128,v256`, and `ModuleGuardTests` passes.
A27. [test, neg, high] The change adds no project (gate 2) and no native import (`CorePortabilityTests`), and the core builds with zero warnings at `latest-recommended`.
A28. [test, high] Every new public type and member is XML-documented with CS1591 an error, and the `## GIF` section of `src/Darkraise/Imaging/README.md` holds a sample equal to a test's body (gate 8).
A29. [test, high] On Linux, `DocumentManager` opens a three-frame GIF as its composited frame 0 with one `FirstFrameOnly` warning, and a GIF with corrupt LZW data in frame 0 with a `RecoveredCorruptData` warning whose text contains `gif.corrupt-frame-data`, instead of failing.
A30. [test, high] On a `windows=true` dispatch, `CodecRegistry.CreateDefault().ToBuilder().AddWindowsCodecs()` decodes GIF through `GifCodec` and holds no `WicGifCodec`; `GifWicParityTests` keeps its WIC check and finds `GifCodec`'s frame 0 equal to WIC's on the encoder's files; the Win32UI suite passes with only the tests Decision 12 and §7's list name changed.
A31. [test, neg, high] An editor export to GIF with `GifOptions(Dither: false)` of a single frame of at most 255 colours, from a document holding no XMP, writes the same bytes before and after the epic (recorded from `master`), and every single-frame golden of `GifEncodeGoldenTests` is unchanged.
A32. [test, confirmed] Dispose-to-background always clears the frame's region to transparent (0, 0, 0, 0), as Chromium and Firefox do; any case where libnsgif clears to the background colour instead (believed: a disposed frame with no transparency flag) is listed in `source.json` `excluded` with a hand-computed test.
A33. [test, high] A NETSCAPE2.0 count `n` of 1 or more reads back as `LoopCount` `n + 1`, a count of 0 as 0 and no loop extension as 1 (Decision 8).
A34. [test, high] An animation encoded in `Local` and in `Global` mode from one buffer that the caller rewrites between frames decodes back to the frames as they were when each was pulled.
A35. [test, neg, high] `GifCodec.Encode` with XMP holding a 0x00 byte throws `ArgumentException` and writes nothing; a GIF export with `MetadataPolicy.Preserve` of a document whose XMP holds a 0x00 byte succeeds without it, with an `export.metadata-not-carried` warning.
A36. [test, high] A later frame whose changed region holds exactly `MaxColors` colours and has unchanged pixels inside it draws those pixels instead of skipping them and stays on the exact path, decoding to its input frame.
A37. [test, neg, high] An input ending inside a graphic control, application or metadata extension, inside a local colour table, after a local table with fewer than three bytes left (no frame), and inside data sub-blocks gives the frame count and frames of §3's closed list with one `gif.truncated` warning each, the same from `Identify` and every decode, and keeps no partial metadata (a loop block whose first sub-block is complete keeps its count, §3 Errors).
A38. [test, high] The file holding Wu's quantizer carries an origin header naming the Graphics Gems II gem, its published C code and the owner's attestation, `THIRD-PARTY-NOTICES.md` lists it, and `PortedFileHeaderTests` passes.
A39. [test, high] An `Rgba8` frame encodes to the same bytes as its `Bgra8` twin, and a sink that chooses `Bgra8` through `IFormatChoosingSink` receives rows equal to the `Rgba8` decode with red and blue swapped.

## Riskiest assumption

That libnsgif behaves as a browser does on the divergent cases of Decision 7 and recovers damaged files the way
Decision 3 describes, so that it can serve as the oracle for compositing and recovery. If it clears disposal-2 regions
to the background colour, or refuses the truncated and corrupt cases instead of decoding them, the corpus either pins
non-browser behaviour or leaves recovery covered only by hand-computed tests. Evidence: libnsgif is NetSurf's decoder
and is vendored by libvips and GEGL; a 2022 GEGL update of its vendored libnsgif notes that an early end-of-image code
is treated as recoverable (lists.gnome.org commits-list 2022-03, read 2026-12-03). Its handling of the rest of
Decision 7's list is unverified — the plan's first task verifies it, records each row, and stops for the owner on any row
that differs from the expected answer before the decoder is written.

## Critic findings

Architecture critic (`dforge:judge-opus`, 2026-12-03): 0 Blocker, 3 High, 6 Medium, 6 Nit.

- [High] Decision 7 (a) single-valued while the encoder's clears depend on it — fixed: the record may be conditional, every animation frame written with disposal 2 carries the transparency flag and index, `Global` writes background index 0, a `deviation` manifest field exists for an owner ruling against libnsgif, `gif-encode` gains an opaque clearing frame (Decision 7, §5, §6, A16, A32).
- [High] `Local` mode kept caller buffers the caller may reuse — fixed: owned pooled copies of `T_{k-1}`, `T_k` and `T_{k+1}`, cost documented (§5 Copies, A34).
- [High] XMP carriage underspecified; a 0x00 byte breaks the file — fixed: decode reconstruction stated (§3 Metadata), the encoder refuses XMP with 0x00 and `ExportService` drops it with a warning (§5, §7, A35); a decode case without the magic trailer added (§6, A14). Answered, not taken: a corpus case written by ExifTool; the generator writes XMP as the XMP specification part 3 does, and adding ExifTool as a reference tool buys no oracle the trailer and no-trailer cases lack.
- [Medium] Disposal-3 copies and `Array.MaxLength` — fixed: one copy of the largest region charged once; past `Array.MaxLength` is `ImageLimitExceededException` (§4, A8).
- [Medium] Skip rule ambiguous at exactly `MaxColors` — fixed: unchanged pixels are drawn when skipping would leave the exact path (§5, §6, A36).
- [Medium] `Local` mode leaves earlier frames written on a frame error — answered: streaming is kept by design, since a GIF header holds no frame count and buffering every frame is what `Global` does; the truncated output is documented on `GifCodec.Encode` and in the README, with the instruction to discard it (§5 Errors).
- [Medium] Benchmark corpus all stills — fixed: three 8-frame photo animations and a 60-frame sprite animation added (Decision 13).
- [Medium] cgit snapshot pins unstable — fixed: NetSurf's release tarball pinned, git tag as mirror, direct `cc` build (§6).
- [Medium] Truncation outside LZW data unspecified — fixed: closed list in §3 Errors (A37).
- [Nit] Two in-repo callers missing from Decision 11 — fixed.
- [Nit] No `Bgra8` offer to `IFormatChoosingSink` — fixed (§2).
- [Nit] Exception for a refused version — fixed: `UnsupportedFormatException` (§2, A6).
- [Nit] Quantizer and dither arithmetic unspecified while hashes are pinned — fixed: integer or scalar `float`, no vector path (§5 Copies).
- [Nit] Decision 7 recoveries silent — answered: silence is deliberate, as browsers show them silently (Decision 7).
- [Nit] Duplicated `generate.py` sentence; A31 must exclude XMP — fixed.

## Review rulings

Fable spec review, round 1 (`dforge:judge-fable`, 2026-12-03): 16 rulings, 1 undecided (A32, asked at the spec review), open 0 Blocker, 0 High; 18 Medium and 14 Nit findings, all applied above.

- Decision 7 upheld: libnsgif decides the divergent cases; every row carries an expected answer and the truncation points are row (m).
- Decision 7 (g): the decoder accepts 1 to 8 whatever libnsgif accepts (shared codec primitives spec, M2 register #15); a value libnsgif decodes outside it is `excluded`.
- Deviations from libnsgif go to `source.json` `excluded` with a hand-computed test and a register row; no `deviation` manifest field.
- Rows (g), (h) and (j) warn with §2's codes, and the truncations of row (m) warn; every other recovery is silent.
- Decision 8 and A33: `LoopCount` counts plays, so `n` reads as `n + 1`; the contract fixes the meaning; A33 is `high`.
- Decision 9 upheld; the manifest's `delayTicks` are the stored centiseconds.
- Decision 10 upheld; the canvas is the size the walk settles.
- Decision 11 upheld under the no-shim rule; the darkcloud and doment searches are clean, the modder and darkfoto unverified, and no released tag holds the API.
- Decision 12 upheld; the list of Windows tests is completed in §7.
- Decision 13 upheld, libnsgif as `gif.decode`'s native because giflib has no compositor; the photograph animations are built to stay within 256 colours.
- Decision 14 changed: the Wu file carries an origin header and a notice (A38).
- A18 keeps the relative bar and runs under `Category=Corpus` in gate 6's dispatch; it is `high`.
- No early CI run for the first task; it runs on the dev host.
- References are canonical `rgba16` PAMs.
- A walk that ends with no frame is `MalformedFileException`, whatever ended it.
- Where the input can end is recorded from libnsgif (row (m)) before the decoder is written.

Decision 7 owner rulings (ruling seat `dforge:judge-fable`, approved by the owner 2026-12-04, after Task 2's record):
rows (b), (i), (l) and (m) follow libnsgif; row (g) keeps the spec, with code sizes 0, 1, 9-11 and 12 or more excluded.
The text above states each rule.
