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
