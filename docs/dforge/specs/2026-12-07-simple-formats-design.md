# Simple formats: BMP, ICO, TGA, PNM, QOI — design

**Written 2026-12-07.** M2 epic #5 of the portable media stack
(`docs/dforge/specs/2026-11-24-portable-media-stack-design.md`: R20 BMP (every header version, RLE), ICO/CUR, TGA,
PNM/PAM/PFM and QOI decode and encode; R2 untrusted input, R3 fuzz, R4 speed, R5 conformance, R6 ported code, R7
documentation; M2 register #13). darkraise-framework at `7366ff5fb` (`master`, the WebP epic merged), branch
`feat/simple-formats`.

**Execution strategy:** sequential — inline execution

**Depth:** full — risk,new-subsystem

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-12-07).

1. **Process.** Not asked: the request is "write its spec", which is the full dforge flow.
2. **The WebP branch first.** Asked where this epic starts, because `auto/webp-codec` was finished and unmerged with
   gate 5 red only on failures `master` itself carries (`PngApngQa` a27 twice, Git Ep04 A12, testing tooling a1, a7,
   a10). Answer: **"Merge WebP first (Recommended)"**: merged into local `master` as `92f3510b2` (no push), the red
   gate 5 accepted by that answer, the plan recorded as completed in `7366ff5fb`; this epic starts from that commit.
3. **Oracle (the approach).** Asked which references decide the decoders' output: per-format references, one FFmpeg
   build for all five, or the generator's pixels alone (the do-less option, which R5 does not allow without an
   exception per format). Answer: **"Per-format references (Recommended)"**: generated corpora plus the public suites
   (bmpsuite 2.8, the QOI reference images); pixels from pinned native decoders (libnsbmp for BMP and ICO, `qoi.h` for
   QOI, Netpbm for PNM/PAM/PFM, stb_image for TGA), cross-checked against the generator's own pixels; BMP edge cases
   move from today's WIC rules to libnsbmp, and the plan's first task lists every file where the two differ and stops
   for the owner's ruling.
4. **Damaged input.** Answer: **"Recover and warn (Recommended)"**: a file cut off or corrupt inside its pixel data
   keeps what was decoded, the rest is left unpainted, and one warning is added that the editor maps to
   `RecoveredCorruptData`; a damaged header or an impossible structure is still refused. This changes `BmpCodec`,
   which today refuses a truncated uncompressed file (`BmpCodec.cs:91-92`) and stops silently on truncated RLE data.
5. **Encoder scope.** Answer: **"Full options (Recommended)"**: BMP 1/4/8-bit palette (exact when the colours fit,
   otherwise the GIF quantizers and dithers), 16-bit, 24-bit, 32-bit with alpha, RLE4/RLE8 and an ICC profile; ICO/CUR
   with several sizes in one file, BMP or PNG entries and cursor hotspots; TGA true colour, gray and palette, with or
   without RLE; PNM plain and raw PBM/PGM/PPM at 8 and 16 bit, PAM and PFM; QOI RGB and RGBA.

Finish: keep

The `Finish:` line follows `CLAUDE.md`'s standing rule (end of a plan: commit locally, keep the branch), not a
question.

Rulings made while writing, not asked (the critic and Fable check them):

6. **Six codecs, five folders.** `BmpCodec` (extended in place), `IcoCodec` and `CurCodec` (one container, two format
   ids, over one internal `IconFile` reader and writer in `Codecs/Ico/`), `TgaCodec`, `PnmCodec` (one codec for PBM,
   PGM, PPM, PAM and PFM, format id `pnm`) and `QoiCodec`, in `Darkraise.Imaging.Codecs.{Bmp,Ico,Tga,Pnm,Qoi}`. All
   six are public; the five new ones join `CodecRegistry.CreateDefault()` at `CodecPriority.Default`, after the existing
   five (`BmpCodec` is already there).
7. **Pixel formats delivered.** BMP stays `Bgra8` (today's contract, which the engine and its tests hold). ICO and CUR
   deliver `Bgra8`. TGA delivers `Bgra8` for true-colour and colour-mapped images, `Gray8` for 8-bit gray and
   `GrayAlpha8` for 16-bit gray with alpha. PNM delivers what the file stores: `Gray8` (PBM, and PGM up to maxval
   255), `Gray16`, `Rgb8`, `Rgb16`, and for PAM also `GrayAlpha8/16` and `Rgba8/16`; PFM delivers 32-bit float gray
   (`Pf`) or RGB (`PF`), the formats `new PixelFormat(ColorModel.Gray|Rgb, SampleType.Float32, …)` describes, which
   `PixelConverter` already converts (`PixelConverter.cs:135-139`). QOI delivers `Rgb8` or `Rgba8` by its channel
   byte. No codec offers a second format through `IFormatChoosingSink`; `ConvertingSink` converts as for any codec.
8. **An icon's images are frames, best first.** Frame 0 is the image with the most pixels, ties broken by the higher
   bit depth, then by directory order; the other images follow in the same order. So `Decode` with the default
   request, `DocumentManager` and a thumbnailer get the image a viewer would show, and `ImageInfo.Width` and `Height`
   are frame 0's. Frames differ in size: each frame's `ImageHeader.Size` is its own. `Animation` is null and every
   delay is zero. `IconDirectory.Read` (§2) lists the entries in file order with the frame index and the decoded
   size of each, which is how a caller learns a frame's size before decoding it; a `Region` is in the coordinates
   of the frame decoded (§3, Icon frames). The owner confirms the order at the spec review (A14).
9. **Shared palette reduction.** The palette encoders of BMP, ICO and TGA use the GIF epic's quantizers (median cut,
   Wu) and dithers (none, Floyd–Steinberg, ordered) through one internal entry point; the public enums become
   `PaletteQuantizer` and `PaletteDither` in `Darkraise.Imaging.Codecs`, replacing `GifQuantizerKind` and `GifDither`
   with no shim (no released version holds either: tags `v1.0.0` and `v1.0.1` have no `GifEncoderOptions.cs`, GIF spec
   Decision 11). The edit under `Codecs/Gif/` costs one more `gif-decode` campaign. The owner confirms this at the
   spec review (A27); the alternative types the new options with the two GIF enums and leaves `Codecs/Gif/` alone.
10. **Metadata.** BMP reads an embedded ICC profile from a 124-byte header (`PROFILE_EMBEDDED`; a linked profile is
    ignored) and writes one, charged against `MaxMetadataBytes`; its `MetadataSupport` is `IccProfile`. ICO, CUR, TGA,
    PNM and QOI report `None`: a PNG entry's metadata, TGA's extension-area text and PNM comments are skipped.
    `Identify` reads the BMP profile at its offset too, so `Identify` and `Decode` report the same profile.
11. **No UI part and no engine export.** The editor's Export As dialog gains no pane for these formats (a deferred
    register row, as the GIF and WebP epics deferred theirs), and `ExportService` gains no `FormatOptions` record or
    mapping for them: `GifOptions` and `WebPOptions` existed before their epics, these formats have none, and the
    engine's export of every format through the managed codecs is R56, M5 register #4 ("Engine on managed codecs"),
    named by a deferred row here. Until then no export settings can name one of them (`ExportSettings.FormatIdOf`,
    `ExportSettings.cs:60-70`, knows no options type for them, and `ExportService.cs:191-209` maps none), and the
    encoders are reached through `CodecRegistry.Encode`.
    `DocumentManager` opens each format through the registry on every platform:
    frame 0, with the existing `FirstFrameOnly` warning for an icon of several images and one `RecoveredCorruptData`
    per decode warning.
12. **The references decide the edge cases.** Each decoder follows its reference on a closed list (§3), and the plan's
    first task records the reference's behaviour for every row in the corpus README, from its source and from probes,
    before any decoder C# is written. Each row has an expected answer; a row the reference decodes to a different
    answer stops the first task for the owner, and a row the reference refuses takes §6's fallback. A case where the decoder deliberately differs (an owner ruling, or a file the reference
    refuses and Decision 4 recovers) goes in `source.json` `excluded` with its reason, a hand-computed unit test and a
    register row, as the GIF and WebP epics did. For BMP the same task also lists every file of today's
    `BmpCodecTests` and `BmpWicParityTests` whose expected outcome changes (pixels, or a refusal that becomes a
    decode), and always stops for the owner's ruling
    on that list, whether or not libnsbmp matches the expected answers (Decision 3). One difference from a
    reference is decided by this spec, so approving the spec approves it and the first task does not stop on it:
    list T (b) honours the TGA extension area's attributes type, which stb_image does not read. A damaged case
    the reference decodes to other pixels than §3's recovery rule gives (inference from `qoi.h`: a truncated
    stream repeats the last pixel where §3 writes zeros) is a difference Decision 4 already ruled: it goes to
    `excluded` with its hand-computed test and a register row, and does not stop the first task.
13. **Benchmarks.** Eight rows, `compare` `exact`, bar 2.0, not gated: `bmp.decode` (libnsbmp), `bmp.encode`
    (stb_image_write), `tga.decode` (stb_image), `tga.encode` (stb_image_write), `pnm.decode` and `pnm.encode`
    (libnetpbm), `qoi.decode` and `qoi.encode` (`qoi.h`). A decode row checksums both sides' pixels; an encode row
    decodes both outputs and checksums the pixels, so header layout does not matter, except `qoi.encode`, whose bytes
    are compared. ICO and CUR get no row: their payload code is the BMP and PNG rows' code. R4 names no native for
    these formats, so the corpus's own references are used.
14. **Ported code.** `qoi.h`'s encoder fixes the choice among QOI's operations, and A21 makes the managed encoder's
    bytes equal to it, so the file holding the QOI encoder and decoder carries an origin header naming `qoi.h`, its
    pinned commit and the owner's attestation, and `THIRD-PARTY-NOTICES.md` gains the entry (R6). BMP, ICO, TGA and
    PNM are written from their specifications. The reference tools are not listed in the notices (libpng is not).
15. **Out of this epic, each a deferred register row:** BMP OS/2 Huffman 1D compression (it needs M4's CCITT decoder,
    R23); 64-bit BMP; TGA image types 32 and 33; the editor's export panes and the engine's export mapping
    (Decision 11); writing PNM with a maxval other than 255 or 65,535; a per-frame size in
    `CodecRegistry.DecodeRegion`'s bounds check (§3, Icon frames); the stale sentence of `ImageInfo.Warnings`' XML
    doc ("`Identify` returns none", `ImageInfo.cs:50`, already untrue for GIF and WebP; the file is frozen by §4);
    recovery of a truncated or corrupt PNG payload: in an icon entry or a `BI_PNG` BMP it is dropped or refused as
    `PngCodec` refuses it, an exception to Decision 4 that the owner approves with this spec, because the recovery
    belongs in `PngCodec` and would cost `png-decode`, `bmp-decode` and `ico-decode` campaigns.
    Each of the three refused inputs fails with `UnsupportedFormatException`.

## 1. Scope

In:

- **Decode (R20):** BMP with header sizes 12, 16 to 64 (OS/2 2.x), 40, 52, 56, 108 and 124; 1, 2, 4, 8, 16, 24 and
  32 bits; `BI_RGB`, RLE4, RLE8, OS/2 RLE24, `BI_BITFIELDS` and `BI_ALPHABITFIELDS` with any contiguous masks;
  top-down and bottom-up; embedded `BI_PNG` and `BI_JPEG` images through `PngCodec` and `JpegCodec`; an embedded ICC
  profile. ICO and CUR with BMP entries (1 to 32 bits, with the AND mask) and PNG entries, every image as a frame.
  TGA types 1, 2, 3, 9, 10 and 11, 8 to 32 bits, 15 to 32-bit colour maps, the four origins. PNM `P1` to `P6`, PAM
  `P7`, PFM `PF` and `Pf`, maxval 1 to 65,535. QOI.
- **Identify** for each, reading headers only (§3).
- **Encode (R20):** the options of Decision 5 (§5).
- **Untrusted input:** R2 for all six codecs and M2 register #13 (§4).
- **Programme duties:** decode and encode conformance corpora (R5), five fuzz targets (R3), eight benchmark rows
  (R4), NativeAOT checks, documentation (R7).

Out: the rows of Decision 15; `DecodeRequest.TargetSize` (ignored, as PNG and GIF ignore it); `NativeRegionDecode`;
animated cursors (`.ani`); Windows icon resources inside executables; PNM files holding several images (only the
first is read); thresholding or dithering to 1 bit for PBM.

## 2. Public API

All codecs are stateless and safe to call concurrently. `Format` values:

| Codec | Id | Extensions | MIME types |
|---|---|---|---|
| `BmpCodec` | `bmp` | `.bmp`, `.dib` | `image/bmp` |
| `IcoCodec` | `ico` | `.ico` | `image/vnd.microsoft.icon`, `image/x-icon` |
| `CurCodec` | `cur` | `.cur` | `image/x-win-bitmap` |
| `TgaCodec` | `tga` | `.tga`, `.icb`, `.vda`, `.vst` | `image/x-tga`, `image/x-targa` |
| `PnmCodec` | `pnm` | `.pnm`, `.pbm`, `.pgm`, `.ppm`, `.pam`, `.pfm` | `image/x-portable-anymap`, `-bitmap`, `-graymap`, `-pixmap`, `-arbitrarymap`, `-floatmap` |
| `QoiCodec` | `qoi` | `.qoi` | `image/qoi` |

- **Capabilities.** Every codec: `Decode | Encode`. `IcoCodec` and `CurCodec` also `MultiFrameDecode |
  MultiFrameEncode`. `MetadataSupport` as Decision 10.
- **Sniffing.** BMP `BM` (unchanged). QOI `qoif`. PNM `P1` to `P7`, `PF` or `Pf` followed by a whitespace byte.
  ICO and CUR: reserved word 0, type word 1 (ICO) or 2 (CUR), a count of at least 1, and a first entry whose reserved
  byte is 0 and whose image offset is at least `6 + 16 × count` (`SniffLength` 22). TGA has no signature, so
  `TgaCodec.Sniff` is always false and `SniffWithHint` accepts one of its extensions with a plausible header (colour
  map type 0 or 1, an image type of §1, a pixel depth of 8, 15, 16, 24 or 32, non-zero width and height). A TGA whose
  first bytes also pass the CUR test is read as a cursor, since a content match outranks a hint
  (`CodecRegistry.cs:59-60`); the XML doc of `TgaCodec` says so. `KnownSignatures.cs` is unchanged.
- **`EncodeFormats`.** BMP, ICO, CUR: `Bgra8`, `Rgba8`. TGA: `Bgra8`, `Rgba8`, `Gray8`, `GrayAlpha8`. PNM: `Gray8`, `Gray16`, `GrayAlpha8`, `GrayAlpha16`,
  `Rgb8`, `Rgb16`, `Rgba8`, `Rgba16`, `Bgra8` and the two float formats of Decision 7. QOI: `Rgb8`, `Rgba8`, `Bgra8`.
- **Options** (records with `init` properties; an out-of-range or undefined value throws
  `ArgumentOutOfRangeException` from the accessor):
  - `BmpEncoderOptions`: `Depth` (`BmpDepth`: `Auto` 0, `Indexed1`, `Indexed4`, `Indexed8`, `Rgb555`, `Rgb565`,
    `Rgb24`, `Argb32`), `Rle` (bool, default false), `Quantizer`, `Dither` (Decision 9), and the base `Metadata`
    (its ICC profile).
  - `IcoEncoderOptions`: `Depth` (`IconDepth`: `Argb32` 0, `Rgb24`, `Indexed8`, `Indexed4`, `Indexed1`),
    `PngThreshold` (`int?`, 1 to 256, default 256: a frame with a side of at least this many pixels is written as a
    PNG entry; null writes no PNG entry), `Quantizer`, `Dither`. `CurEncoderOptions` adds `Hotspots` (`IReadOnlyList<PointI>`, one
    per frame in the order given, empty meaning (0, 0) for each).
  - `TgaEncoderOptions`: `Kind` (`TgaKind`: `Auto` 0, `TrueColor16`, `TrueColor24`, `TrueColor32`, `Gray8`,
    `GrayAlpha16`, `ColorMapped8`), `Rle` (bool, default false), `BottomUp` (bool, default false), `Quantizer`,
    `Dither`.
  - `PnmEncoderOptions`: `Format` (`PnmFormat`: `Auto` 0, `Pbm`, `Pgm`, `Ppm`, `Pam`, `Pfm`), `Plain` (bool, default
    false: the ASCII `P1` to `P3` forms).
  - `QoiEncoderOptions`: `LinearColorspace` (bool, default false: the header's colourspace byte).
- **`IconDirectory`** (public, `Codecs/Ico/`): `static IconDirectory Read(IByteSource source, DecodeLimits limits,
  CancellationToken cancellationToken)` with `IsCursor` and `Entries` (`IconEntry`: `Width`, `Height`,
  `BitsPerPixel`, `IsPng`, `Hotspot`, `Frame`, in file order; `Width` and `Height` are the decoded size, read from
  the entry's bitmap header or PNG `IHDR` and not from the directory bytes (list I (c)), and so is `BitsPerPixel`
  (a cursor's directory holds its hotspot in those two fields); `Frame` is -1 for an entry the walk dropped, whose
  size is the directory's). `ImageInfo.BitsPerSample` is frame 0's.
- **Warning codes** (Decision 4): `bmp.truncated`, `bmp.corrupt-rle`, `ico.truncated`, `ico.corrupt-entry`,
  `tga.truncated`, `tga.corrupt-rle`, `pnm.truncated`, `pnm.corrupt-sample`, `qoi.truncated`. A warning that the
  header and the source length alone establish is structural and `Identify` reports it too (uncompressed BMP and TGA,
  raw PNM, PFM, and both ICO warnings); the others are found only by a decode. Each warning's message names the
  byte offset of the damage and, for an icon, the directory entry's index.

## 3. Decoders

**Shared shape.** Each decoder reads its header, checks limits (§4), calls `sink.Begin`, then delivers bands of at
most 256 rows top-down from pooled buffers (`CodecBuffers`), as `BmpCodec` does today. No decoder holds a whole
decoded image. A format stored bottom-up with a sequential stream (BMP RLE, bottom-up TGA RLE) uses BMP's existing
method: one pass over the stream records where each band's data starts, then each band is decoded alone
(`BmpCodec.cs:332-337`).

**Recovery (Decision 4), the same rule in every format.** Pixels decoded before the damage are kept; every pixel
after it has all samples zero (transparent where the delivered format has alpha, black otherwise); one warning is
added and the decode succeeds. `*.truncated` means the input ended inside pixel data, an RLE command's operand
bytes included. `bmp.corrupt-rle` means a run or delta met after the cursor has moved above the top row (painting
stops there); a run past the right edge stays clipped without a warning, as
`Decode_Rle8_DropsWritesPastTheRow_AndStopsWhereAStreamEnds` holds today. `tga.corrupt-rle` means a packet that
holds more pixels than the image has left (the pixels that fit are kept). `pnm.corrupt-sample` means a
plain-format token that is not a number or a sample above maxval (a non-numeric token reads as zero and a sample
above maxval is clamped to maxval, and decoding goes on); it is added at most once per decode and names the first
such token. An icon adds one warning per affected entry. An input that ends after its last pixel is complete whatever trailer is missing (a QOI end marker, a TGA
footer). Refused with `MalformedFileException`: a missing or cut header or directory; a palette cut by the end of the
file; a zero or negative size; a header field outside its format's values.

Icon entries: a BMP entry whose 40-byte header and palette are inside the file but whose rows or AND mask run past
its end is decoded by the rule above (rows kept, the rest zero, list I (e) for the mask) with `ico.truncated`, so a
one-image icon cut inside its pixels still opens. An entry is dropped, also with `ico.truncated`, when its bitmap
header or palette is not wholly inside the file, or when it is a PNG entry whose bytes are not wholly inside the
file (`PngCodec` refuses a truncated PNG, and `Codecs/Png/` is frozen by §4). An entry whose payload starts with
neither a PNG signature and a readable `IHDR` nor a usable 40-byte bitmap header is dropped with
`ico.corrupt-entry`, and so is an entry that would take the sum of the kept entries' byte lengths (each clipped
to the file), in directory order, past the source's length (§4). An icon with no entry left is refused. Every
entry, BMP or PNG, is read through the slice view of its own byte range (its offset and declared length, clipped
to the file), and "past its end" above means that range's end: a BMP entry whose header needs more bytes than its
range holds is recovered with `ico.truncated`, and bytes outside the range are never read. Each entry's size,
from the bitmap header or the `IHDR`, goes through `CheckImage` in the walk.

**BMP.** `ParseHeader` grows to the header sizes, depths and compressions of §1. Masks may be any contiguous bit
runs; a non-contiguous or overlapping mask is refused. `BI_PNG` and `BI_JPEG` payloads are decoded by `PngCodec` and
`JpegCodec` under the caller's limits and converted to `Bgra8`. List B, the rows libnsbmp and bmpsuite settle, each
with its expected answer: (a) 32-bit `BI_RGB`: the fourth byte ignored, opaque (today's rule); (b) alpha honoured
for `BI_BITFIELDS` with an alpha mask in a 56, 108 or 124-byte header and for `BI_ALPHABITFIELDS`; (c) a pixel no
RLE command paints: transparent (today: opaque black); (d) an index past the palette: opaque black; (e) RLE in a
top-down file: refused, as today; (f) `colorsUsed` 0 or above `2^bits` reads `2^bits` entries, entries past the pixel offset are not read, an
entry not read is opaque black and extra entries are ignored (today's `ReadPalette`); (g) a pixel offset past the
end or inside the header or masks is `MalformedFileException`, and one inside the palette keeps the entries before
it (today's rules); (h) channel widening: bit replication for a channel narrower
than 8 bits, the top 8 bits for a wider one (today's rule); (i) every `g/` file of bmpsuite decodes to the suite's
reference image; each `q/` file decodes to it or is refused with `UnsupportedFormatException`, per file; each `b/`
file is refused or recovered by the rule above, per file; `x/` files are refused; (j) a header of 16 to 64 bytes
is read with one table for the compression field, whatever its size: 3 with 1 bit is OS/2 Huffman 1D
(`UnsupportedFormatException`, Decision 15), 3 with 16 or 32 bits is `BI_BITFIELDS`, 4 with 24 bits is OS/2 RLE24, 4
with 0 bits is `BI_JPEG`, 5 with 0 bits is `BI_PNG`, 6 with 16 or 32 bits is `BI_ALPHABITFIELDS`, and any other
pairing of compression 3 to 6 with a bit count is `MalformedFileException`; (k) an alpha channel that is zero in every pixel is kept as stored (a fully transparent
image), with no fallback to opaque, so a fully transparent `Argb32` encode decodes back to itself; if the owner
rules for opaque on the first task's record, an uncompressed file gets a first pass over its alpha bytes through
`ReadAt`, and §5 and A18 take an exception for that image.

An ICC profile whose offset and size are not wholly inside the file is not reported, without a warning, and the
image decodes; `Identify` and `Decode` agree on it.

Nested payloads. A `BI_PNG` or `BI_JPEG` payload is read through an internal slice view of the source (a new
internal type in `Codecs/`; `Darkraise.IO` is unchanged) with a request that carries only `Limits`: never the
caller's `TargetSize` or `Region`. The payload's own size must equal the BMP header's, or the file is
`MalformedFileException`; `Identify` runs the payload codec's `Identify` on the slice to check it, so `Identify`
and `Decode` agree. The payload's warnings pass through under their own codes (`jpeg.truncated`,
`jpeg.corrupt-data`) and are decode-only; its pixel bytes are charged once; an exception of the payload's codec
propagates unchanged. A payload's own metadata and EXIF orientation are not reported, and an APNG payload
contributes its frame 0. A truncated or corrupt PNG payload is refused as `PngCodec` refuses it (Decision 15).

**ICO and CUR.** `IconFile` reads the 6-byte header and the 16-byte entries, drops entries by the recovery rule and
orders the rest (Decision 8). A BMP entry is a 40-byte header whose height counts the XOR image and the AND mask
together, a palette, the XOR rows and the 1-bit AND rows; it is decoded through `BmpCodec`'s internal row decoders.
List I: (a) below 32 bits the AND mask gives alpha 0 or 255; (b) at 32 bits the stored alpha is used, and when every
stored alpha is 0 the AND mask is used instead; (c) an entry's directory size of 0 means 256; the bitmap header's
size wins over the directory's when they differ; (d) a PNG entry is decoded by `PngCodec` and converted to `Bgra8`;
(e) an entry with a missing or short AND mask: opaque where missing; (f) a CUR's hotspot outside its image: kept as
stored; (g) a PNG entry's size is its `IHDR`'s, whatever the directory says, and the walk reads only the entry's
first 33 bytes (the signature and `IHDR`), never `PngCodec.Identify`, whose chunk walk would make overlapping
entries quadratic; (h) a PNG entry whose `IHDR` reads but whose decode `PngCodec` refuses makes the decode of that
frame fail with `PngCodec`'s exception (`DecodeFrames` has then delivered the frames before it); its warnings
pass through under their own codes.

Icon frames. Frames differ in size, which no earlier codec's do. `DecodeRequest.Region` is in the coordinates of
the frame decoded: `Decode` and `DecodeFrames` deliver each frame's intersection with the region and throw
`ArgumentOutOfRangeException` for a frame the region misses, as `GifCodec` does for its canvas
(`GifCodec.cs:123-128`). `CodecRegistry.DecodeRegion` checks a region against `Identify`'s size, which is frame
0's (`CodecRegistry.cs:250-259`), so for another frame of an icon it can refuse a region that fits that frame or
pass one that does not (the second surfaces as `CodecFaultException` around `RegionSink`'s
`ArgumentOutOfRangeException`). No caller decodes a region of a later icon frame today; a caller that will reads
the frame's size from `IconDirectory` and calls the codec's own `DecodeRegion`. The registry's check gets a
per-frame size when a second format needs one (TIFF pages, M5): a deferred register row (Decision 15).

**TGA.** The 18-byte header, the image id (skipped), the colour map, then pixel data, raw or RLE; the 26-byte footer
and extension area are read only to honour the attributes type. List T: (a) 15 and 16-bit pixels are 5-5-5 and
opaque, the top bit ignored; (b) 32-bit pixels keep their alpha unless the extension area's attributes type is 0, 1
or 2, which makes the image opaque; type 4 (premultiplied) is delivered with its stored samples and reported as
straight alpha (stb_image does not read the extension area, inference, so (b)'s attributes cases are expected to
differ from it and go to `excluded` with hand-computed tests, §6); (c) the right-to-left
origin bit is honoured; (d) with a colour map whose first index is not 0, index `i` reads entry `i - first`, and an index outside the map
is opaque black as list B (d); (e) an RLE packet that crosses a row end
continues on the next row; (f) types 32 and 33 and non-zero interleave bits: `UnsupportedFormatException`; (g) a
colour-mapped image with no colour map, type 0 and any other type: `MalformedFileException`; (h) a 5-bit channel
widens to 8 bits as stb_image does (from memory, unverified: `v × 255 / 31` truncating, which is not BMP's bit
replication); the first task quotes its lines and the generator uses that rule.

**PNM, PAM, PFM.** The header is whitespace-separated tokens with `#` comments; `PnmHeader` reads at most 65,536
bytes of it and refuses a longer one. Samples scale to the full range of their 8 or 16-bit type by
`(v × full + maxval / 2) / maxval` in integer arithmetic; a maxval above 255 reads two bytes, most significant
first. List N: (a) PBM: 1 is black (0), 0 is white (255); plain PBM digits need no whitespace between them; (b) the
scaling above equals libnetpbm's (inference: the first task quotes its lines); (c) PAM: depth 1 gray, 2 gray with
alpha, 3 RGB, 4 RGB with alpha, whatever `TUPLTYPE` says, and depth above 4 refused with
`UnsupportedFormatException`; `BLACKANDWHITE` samples are 0 and maxval 1; (d) PFM: rows stored bottom-up are
delivered top-down, the scale's sign gives the byte order, samples are delivered as stored (not multiplied by the
scale's magnitude), and a zero, infinite or NaN scale is refused; (e) data after the first image is ignored.

**QOI.** A 14-byte header (`qoif`, big-endian size, channels 3 or 4, colourspace 0 or 1; other values are refused,
as `qoi.h` refuses them), then the chunk stream decoded pixel by pixel with the 64-entry index. List Q: (a) the
index starts all zero and the previous pixel as (0, 0, 0, 255); (b) with 3 channels alpha chunks still update the
state but `Rgb8` is delivered; (c) the 8-byte end marker is not required.

**Identify.** BMP: the first 2,048 bytes, as today, plus the ICC profile at its offset and, for `BI_PNG` and
`BI_JPEG`, the payload codec's `Identify` on the slice. ICO and CUR: the directory and each entry's first 40 bytes
(a PNG entry's first 33). TGA: the header, colour-map size and footer. PNM: the header. QOI: 14 bytes.
`FrameCount` is always set. `Identify` and every decode report the same size, format, frame count and structural
warnings.

## 4. Untrusted input (R2, gate 7, M2 register #13)

- **Caps before allocation.** Every declared size goes through `DecodeLimits.CheckImage` before a buffer is sized
  from it, including an icon entry's bitmap header. The delivered pixel bytes of a decode (width × height × bytes
  per pixel, per frame, cumulatively over the frames a call decodes) are charged against `MaxDecompressedBytes`
  before decoding. An icon's entry count is checked against `MaxFrames` before the entry list is allocated, and the
  kept entries' byte lengths sum to at most the source's length (§3), so entries that overlap cannot make one call
  read or decode the same bytes more often than the file is long. The BMP
  ICC profile is charged against `MaxMetadataBytes` before it is read. The only buffers sized by the file are one
  band, one input band, a palette of 256 entries, the per-band cursor table (one entry per 256 rows) and, for BMP
  RLE as today, the compressed stream, which the registry's `MaxInputBytes` bounds. Nested PNG and JPEG decodes run
  under the same `DecodeLimits`.
- **Cancellation.** Every decoder checks the token once per band and, inside any loop that can consume input without
  finishing a row (BMP, TGA and QOI run decoding, the BMP and TGA first pass that records band starts, plain PNM
  tokens, the PNM header), at least once per 1 MiB of input. Register #13: `BmpCodec`'s RLE first pass and per-band
  re-walk (`BmpCodec.cs:366-370`, `:387`) gain these checks. Encoders check once per band of 256 rows.
- **Typed failures.** Malformed input fails only with `MalformedFileException`, `UnsupportedFormatException` or
  `ImageLimitExceededException`.
- **Fuzz targets** (`tests/Darkraise.Imaging.Testing/Fuzzing/`, registered in `FuzzTargets.cs`, assets
  `fuzz.<id>`): `bmp-decode`, `ico-decode` (ICO and CUR, by what the input sniffs as), `tga-decode`, `pnm-decode`,
  `qoi-decode`. Each returns early on an input its codec's `Sniff` refuses, except `tga-decode`, which asks
  `SniffWithHint(header, ".tga")` because `TgaCodec.Sniff` is always false. Each then runs `Identify` and a decode
  (`ico-decode`: by a selector byte, `DecodeFrames` over every frame, `Decode` of one, or `Decode` of one with a
  `Region` inside that frame's size from `IconDirectory`), under limits of the `png-decode` target's size
  (`PngDecodeTarget.cs`), seeded from its conformance cases. A test replays each target's undamaged seeds through
  its `RunHook` seam and fails unless every one reaches a decode. Its oracle fails an input whose decode disagrees with `Identify` on size, format, frame count
  or structural warnings, or whose sink sees a contract violation. The plan finds each target's slowest admitted
  input by measurement and lowers the limits until an instrumented run takes under 2 seconds. Gate 4 needs one
  61-minute campaign per target on the final code: five, plus `gif-decode` when A27 stands. `bmp-decode` lists
  `Codecs/Bmp/`, `Codecs/Png/` and `Codecs/Jpeg/`; `ico-decode` lists `Codecs/Ico/`, `Codecs/Bmp/` and
  `Codecs/Png/`, all of which they reach. `IImageCodec.cs`, `ImageInfo.cs`,
  `DecodeLimits.cs`, `DecodeLimitsExtensions.cs`, `CodecBuffers.cs`, `Codecs/Png/`, `Codecs/Jpeg/` and
  `Codecs/WebP/` stay unchanged; if the plan must change a file another target lists, it counts and runs a campaign
  for each such target.

## 5. Encoders

Every encoder writes its whole output only after validating the options against the frames, so a refused encode
writes nothing. A frame outside `EncodeFormats`, several frames to a codec without `MultiFrameEncode`, or an empty
sequence is `ArgumentException`. Lossless paths decode back to the input exactly.

- **BMP.** `Auto` writes `Rgb24` for an image with no pixel of alpha below 255 and `Argb32` otherwise. `Rgb24`,
  `Rgb555`, `Rgb565` and the indexed depths drop alpha. Headers: 40 bytes for `Rgb24`, `Rgb555` and indexed; 40
  bytes with `BI_BITFIELDS` masks for `Rgb565`; 108 bytes with `BI_BITFIELDS` and an alpha mask for `Argb32`; 124
  bytes with `PROFILE_EMBEDDED` whenever an ICC profile is written. Rows are bottom-up. An indexed depth takes the
  exact palette when the image's colours fit, in order of first appearance, and otherwise reduces with `Quantizer`
  and `Dither`. The shared entry point (Decision 9), a new file under `Codecs/` and not under `Codecs/Gif/` (whose
  folder `gif-decode` hashes), takes opaque RGB pixels and a colour count and returns a palette and indices with no
  slot reserved for transparency (GIF's caller keeps reserving its own); BMP, ICO and
  CUR compare RGB alone for the exact palette, their alpha being dropped or carried by the AND mask. `Rle` is valid with `Indexed4` and `Indexed8` only (`ArgumentException` otherwise) and writes
  absolute and encoded runs with end-of-line and end-of-bitmap codes, never a delta.
- **ICO and CUR.** One entry per frame, in the order given; a frame with a side over 256 is refused. A frame at or
  over `PngThreshold` is a PNG entry written by `PngCodec` with default options; otherwise, and always when
  `PngThreshold` is null, a BMP entry at `Depth`
  with its AND mask (alpha below 128 sets the mask bit below 32 bits; at 32 bits the mask mirrors alpha 0). `CurCodec`
  writes type 2 and each frame's hotspot, refusing a hotspot outside its frame or a `Hotspots` list of the wrong
  length.
- **TGA.** `Auto` writes `TrueColor24` without alpha and `TrueColor32` with it, `Gray8` for `Gray8` input and
  `GrayAlpha16` for `GrayAlpha8` input. A gray kind takes only its gray input and a colour kind only `Bgra8` or
  `Rgba8` (`ArgumentException` otherwise), so no encoder converts colour to gray. `Rle` writes run and raw packets
  of at most 128 pixels that never cross a row. Origin top-left unless `BottomUp`. `ColorMapped8` takes the exact
  palette over RGBA, with 32-bit entries when a pixel has alpha below 255 and 24-bit entries otherwise; when the
  colours do not fit it reduces RGB as BMP does and writes 24-bit entries, dropping alpha as BMP's indexed depths
  do (`TgaKind.ColorMapped8`'s XML doc says so). `TrueColor16` and `TrueColor24` drop alpha. Every reduction of
  an 8-bit channel to 5 or 6 bits (BMP `Rgb555` and `Rgb565`, TGA `TrueColor16`) keeps the top bits. A TGA 2.0 footer is always
  written; an extension area is written only for `TrueColor32` and `GrayAlpha16`, to state attributes type 3.
- **PNM.** `Auto` writes PGM for gray, PPM for RGB, PAM when the input has alpha and PFM for float input; a
  `Format` the input cannot fill is refused (alpha to PGM or PPM, non-float to PFM, float to anything else, and to
  `Pbm` any `Gray8` sample other than 0 or 255). Maxval is 255 or 65,535 by the sample type. `Plain` is valid with
  `Pbm`, `Pgm` and `Ppm` and writes lines of at most 70 characters. PFM is written little-endian with scale -1.0,
  rows bottom-up.
- **QOI.** A port of `qoi.h`'s `qoi_encode`, so the bytes equal the reference's for the same pixels and channels.

## 6. Conformance corpora (R5)

All references are canonical `rgba16` PAMs (`PamFile.cs`), except PFM cases, whose references are raw little-endian
32-bit float rows read by a small reader beside `PamFile`. Every manifest case carries the `pixelFormat` the decoder
must report, a damaged case its `warnings`, an icon case its frame sizes in frame order. Pins (`url`, `sha256`,
`licence`, optional `mirror`) live in each corpus's `source.json`, recorded by the first task: libnsbmp's NetSurf
release tarball (0.1.7 or newer), stb_image and stb_image_write at one commit, `qoi.h` at one commit, Netpbm's
release tarball (`libnetpbm` is built, and `pfmtopam` if PFM needs it), bmpsuite 2.8. Each reference tool is a small C file in
`tools/conformance/` built with a direct `cc` (the PNM tool scales each sample to the delivered depth, 255 for a
maxval up to 255 and 65,535 above, with §3's formula before it writes the canonical PAM: scaling straight to 16
bits differs for a maxval that does not divide evenly), and `generate.py` gains each format with its recipe, so
`references=<format>` generates a corpus and `<format>:verify` checks it.

- **Decode corpora** `conformance/{bmp,ico,tga,pnm,qoi}` (assets `conformance.<name>`, gate `commit`, LFS, at most
  2 MiB each): files written by deterministic Python writers (`tools/conformance/<format>_generate.py`), independent
  of the C# encoders, covering every header, depth, compression, origin and variant of §1, sizes 1×1 and odd widths
  that exercise row padding, every row of that format's list in §3, and one case per warning the reference decodes.
  The generator stops unless the reference's pixels equal the pixels it wrote, for every case that is not damaged
  and that the reference decodes. A non-damaged case the reference refuses (the likely ones, all unverified: OS/2
  2.x headers, RLE24, 2-bit, `BI_PNG` and `BI_JPEG` in libnsbmp, type-2 cursors, TGA attributes in stb_image) keeps
  the generator's own pixels as its expected pixels, cross-checked against a second decoder where the repository
  already pins one (libpng for a PNG payload, the suite's reference image for a bmpsuite twin). The case stays in
  the manifest with a new field `oracle: "generator"` (plus the second decoder's name when one checked it), and
  `source.json` lists it under a new key `generatorOracle` (the case id, the reference's refusal, the
  cross-check); `excluded` keeps its meaning of a case left out of the manifest. Each reference gap gets one
  register row, not one per case, and its hand-computed test is the variant's own test of A4, A8 or A9. The first
  task stops for the owner when such cases are more than a quarter of a corpus (the second-reference question of
  the Riskiest assumption), and when any group of the manifest guard (a header size, depth, compression, origin or
  variant) has no case checked by the reference, a second pinned decoder or a public suite's reference image:
  Decision 3 declined the generator's pixels alone, so a group only the generator vouches for is the owner's to
  accept. An icon's PNG entry is always checked by libpng on the extracted payload. PFM is
  read by whichever Netpbm source reads it (libnetpbm or the `pfmtopam` converter; unverified), built from the
  same tarball. A manifest guard fails unless each group has a case.
- **Public suites** (`storage: generated`, only `manifest.json` and `source.json` committed, fetched by
  `generate.py <name> --materialize`, as `webp-suite` is): `conformance/bmp-suite` (bmpsuite 2.8; the expected
  pixels of a file are libnsbmp's where it decodes the file and they equal the suite's own reference image, and the
  suite's reference image otherwise, per the record of list B (i)) and `conformance/qoi-suite` (the QOI reference
  images; expected pixels from `qoi.h`, which must equal the archive's PNG twins decoded by libpng).
- **Encode corpora** `conformance/{bmp,ico,tga,pnm,qoi}-encode` (`encode.json`, gate `commit`, at most 300 cases and
  2 MiB each): a selection over sources (1×1, 7×3, 33×65, a photograph crop, 2, 16, 256 and 257 colours, alpha, an
  icon set of 16, 32, 48 and 256 pixels, 16-bit and float sources for PNM) and every option value of §2. Each case
  records the SHA-256 of the managed encoder's output; the encode theory re-encodes and compares on every leg.
  `references=<format>-encode` decodes every recorded output with that format's reference and fails unless it reads
  the file and its pixels equal the managed decoder's, every lossless case equals its source, and every QOI output
  equals `qoi.h`'s bytes. An output of a variant recorded as a reference gap is checked by the second decoder
  where one is pinned (libpng on each extracted PNG entry; libnsbmp on a cursor with its type word set to 1, if it
  refuses type 2) and otherwise by the managed decode equalling the source, with the case under the same
  `generatorOracle` key. The outputs are written through one `simple-encode-host` .NET host, as `gif-encode-host`
  does for GIF.

`conformance_pending.py` maps each directory to its codec folder by its existing rule (`bmp-suite` to `Codecs/Bmp/`).

## 7. Registry, engine and existing tests

- `CodecRegistry.CreateDefault()` adds the five new codecs (Decision 6); its XML doc, `CodecRegistryResolutionTests`
  and the AOT registry check list them. `AddWindowsCodecs` is unchanged.
- `BmpCodec` gains `Encode`, an ICC profile and warnings; after the owner's ruling on the first task's list
  (Decision 12), `BmpCodecTests` changes where Decision 4 and list B change
  today's behaviour (truncated pixels now recover; `Decode_TruncatedPixelsOrMasks_IsMalformed` keeps its mask rows;
  of `Decode_ABitCountTheCompressionCannotHave_IsMalformed`, the row `(40, 24, 4)` becomes an RLE24 file and
  `(40, 32, 6)` a `BI_ALPHABITFIELDS` file by list B (j), and `(40, 2, BiRgb)` a 2-bit file §1 decodes),
  and `BmpWicParityTests` keeps the files on which WIC and the new rules agree, the others moving to a named list
  that asserts each side's own value (Decision 12).
- If Decision 9 stands: `GifEncoderOptions`, `ExportService`'s GIF mapping, the GIF tests and the AOT GIF check take
  the renamed enums.
- The plan's first code task opens with an inventory of every test in `Darkraise.Tests`, `Darkraise.Win32UI.Tests`
  and `Darkraise.AotTests` that mentions BMP, ICO, TGA, PNM, PAM or QOI or asserts that one of them cannot be
  decoded or encoded; a test outside the imaging folders that needs a change is a finding for the owner, not an
  edit.
- `CHANGELOG.md`: the new codecs; under Changed, BMP's recovery of truncated files and, after the owner's ruling
  on the first task's list, pixels no RLE command paints becoming transparent (list B (c)) and alpha honoured for
  more mask layouts (list B (b)); and, if Decision 9
  stands, the renamed GIF enums under Breaking.

## 8. Benchmarks, NativeAOT, documentation

- **Rows** of Decision 13, with `natives.simple` built from the corpus pins and the corpus `benchmark.simple`
  (`pathGlob` `benchmark/simple/**`, LFS, gate `milestone`): the 24 `benchmark.png` photographs written by the
  managed encoders as 24-bit BMP, 24-bit RLE TGA, PPM and QOI, built by `tools/benchmarks/simple_corpus.py`.
- **NativeAOT:** `Darkraise.AotTests` gains one check per codec (decode a fixture of each variant family, then an
  encode round trip), five in all (ICO and CUR share one), under `--expect v128` and `--expect v128,v256`;
  `--minimum-expected-checks` rises from 111 to 116 in `ci.yml` and `portable-tests.yml`; `ModuleGuardTests` passes.
  The epic adds no SIMD kernel.
- **Documentation:** XML docs on every new public member (CS1591 is an error in `Codecs/`); sections `## BMP`,
  `## ICO and CUR`, `## TGA`, `## PNM` and `## QOI` in `src/Darkraise/Imaging/README.md`, each with a sample held by
  `CodecDocumentationTests` (gate 8), the ICO and CUR section saying that a decode orders frames best first while
  an encode writes them as given, with a sample that re-encodes a cursor with its hotspots mapped through
  `IconEntry.Frame`, and saying, as `IcoCodec`'s XML doc does, that `CodecRegistry.DecodeRegion` checks a region
  against frame 0's size, so a region of a later frame goes through `IconDirectory` and the codec's own
  `DecodeRegion`; the README's codec table, `CLAUDE.md` principle 1a and its Imaging entry name
  the new codecs.

## 9. Testing

Unit tests on hand-built files (one small builder per format in `tests/Darkraise.Tests/Imaging/Codecs/<Format>/`):
every header and variant on hand-computed pixels; every warning and what it keeps; every refusal; every limit with
`AllocationHook`; cancellation at each check point; sniffing, including the TGA and CUR collision. The decode and
encode conformance theories. Encoder tests: each option value, the exact palette path, round trips, option errors.
Concurrency: one instance of each codec decoding 8 files on parallel threads equals serial decodes.

## 10. Plan shape

Suggested cut for dforge:writing-plans: (1) the first task: the five reference tools built from their pins, the
record of lists B, I, T, N and Q and of the BMP files whose pixels change (Decision 12), the generators and the five
decode corpora and two suites, before any C#, on the dev host under the memory cap; a row that differs from its
expected answer stops the task for the owner, a group only the generator vouches for stops it (§6), and the task
always ends with a stop for the owner's ruling on the list of BMP files whose pixels change (Decision 3); (2) BMP: headers, depths, compressions, nested PNG and JPEG, ICC,
recovery, register #13's cancellation; (3) ICO and CUR; (4) TGA; (5) PNM, PAM, PFM; (6) QOI; (7) the shared palette
entry point and the six encoders with their encode corpora; (8) fuzz targets, benchmark rows, NativeAOT checks,
documentation, the Windows dispatch, campaigns and gates. The branch merges `master` before its gates (gate 1).

## Acceptance

A statement that names no entry point is tested on the codec's own members.

A1. [test, high] Every case of `conformance/bmp`, `ico`, `tga`, `pnm` and `qoi` decodes through `CodecRegistry.Decode` (icons through `DecodeFrames`) to pixels equal to its reference at zero tolerance, with the case's `pixelFormat`, frame sizes and warnings; each manifest guard of §6 passes and no manifest has a `pending` mark.
A2. [test, high] Every file of `conformance/bmp-suite` and `conformance/qoi-suite` gives the outcome its manifest records (pixels at zero tolerance, or the named exception) in the `corpus=true` dispatch.
A3. [test, high] On every decode case, `Identify`'s size, pixel format, `FrameCount` and structural warnings equal those `Decode` returns, and `Identify` reads only the byte ranges §3's Identify paragraph lists per format (a read-offset seam).
A4. [test, high] BMP files with header sizes 12, 16, 64, 40, 52, 56, 108 and 124, depths 1, 2, 4, 8, 16, 24 and 32, top-down and bottom-up, RLE4, RLE8, RLE24, `BI_BITFIELDS` and `BI_ALPHABITFIELDS` decode to hand-computed pixels; `BI_PNG` and `BI_JPEG` payloads decode to the pixels `PngCodec` and `JpegCodec` give for the payload alone.
A5. [test, high] A BMP with a 124-byte header and an embedded ICC profile reports the profile's bytes exactly; encoding with a profile and decoding returns it byte-identical; a profile over `MaxMetadataBytes` throws `ImageLimitExceededException`.
A6. [test, high] An ICO holding 16, 32, 48 and 256-pixel images, the last a PNG entry, reports `FrameCount` 4 with frame 0 the 256-pixel image, each frame at its own size, `Animation` null and zero delays; `IconDirectory.Read` lists the four entries in file order with their frame indices; a CUR reports each entry's hotspot.
A7. [test, high] Icon BMP entries of 1, 4, 8 and 24 bits take alpha 0 or 255 from the AND mask; a 32-bit entry uses its stored alpha, and the AND mask when every stored alpha is 0.
A8. [test, high] TGA types 1, 2, 3, 9, 10 and 11 at each depth of §1, with each of the four origins and with RLE packets that cross a row end, decode to hand-computed pixels in the pixel format of Decision 7; each attributes type of list T (b) and a colour map whose first index is not 0 (list T (d)) give that list's pixels.
A9. [test, high] PNM `P1` to `P6`, PAM of depth 1 to 4 and PFM `PF` and `Pf` of both byte orders decode to hand-computed samples in the formats of Decision 7; maxvals 1, 15, 255, 1,023 and 65,535 scale by §3's formula; a PFM's rows come out top-down with the stored values in host byte order.
A10. [test, high] A QOI file using every chunk type decodes to hand-computed pixels as `Rgb8` or `Rgba8` by its channel byte, with or without the end marker.
A11. [test, high] A file of each format cut off inside its pixel data decodes with the pixels before the cut kept, every later sample zero and one `<format>.truncated` warning; a BMP whose RLE stream holds a run after its cursor has moved above the top row gives `bmp.corrupt-rle`, and a TGA whose RLE packet holds more pixels than the image has left gives `tga.corrupt-rle` with the pixels that fit kept; a plain PNM with a non-numeric token gives `pnm.corrupt-sample` and decodes on; an icon whose only BMP entry is cut inside its rows decodes with the rows before the cut kept and `ico.truncated`, and an icon with one entry whose header lies outside the file decodes its other entries with `ico.truncated`; each warning's message names a byte offset and, for an icon, the entry's index.
A12. [test, neg, high] A file of each format with a cut header, palette or directory, a zero size, or a header field outside its values fails with `MalformedFileException`; the three inputs Decision 15 refuses, a TGA with non-zero interleave bits and a PAM of depth above 4 fail with `UnsupportedFormatException`; each pairing of BMP compression and bit count outside list B (j) fails with `MalformedFileException`; an icon with no usable entry, and one whose only entry is a truncated PNG, fail with `MalformedFileException`.
A13. [test, neg, high] For each codec, a declared size past `MaxWidth`, `MaxHeight` or `MaxPixels`, delivered bytes past `MaxDecompressedBytes` and, for icons, an entry count past `MaxFrames` throw `ImageLimitExceededException` before any allocation sized by the offending value (`AllocationHook`); an icon of 1,000 entries that all point at one PNG payload keeps only the entries whose byte lengths sum to at most the file's length, drops the rest with `ico.corrupt-entry`, and its `Identify` reads at most 33 bytes of each entry (the read-offset seam).
A14. [test, medium] An icon's frames are ordered best first: most pixels, then the higher bit depth, then directory order (Decision 8); A6, A19, A31 and §8's README sentence follow this answer. Q: should an icon's frame 0 be its best image (so a default decode shows what a viewer shows), or should frames follow the file's directory order?
A15. [test, neg, high] A token cancelled in each loop §4 names, each encoder's per-band check included, ends the operation with `OperationCanceledException` before the next check point, including `BmpCodec`'s RLE first pass and per-band re-walk on a stream of 4 MiB that paints no row.
A16. [test, neg, high] Every fuzz seed and every damaged conformance case fails, if it fails, only with `MalformedFileException`, `UnsupportedFormatException` or `ImageLimitExceededException`.
A17. [test, high] `CodecRegistry.CreateDefault()` detects each format from content, TGA from content plus one of its extensions, and a TGA with no hint is not detected; a type-2 TGA with a zero colour-map specification is not detected as a cursor.
A18. [test, high] BMP encodes at each `Depth` and with `Rle` at `Indexed4` and `Indexed8` decode back through `BmpCodec` to the input, exactly for `Rgb24` from an opaque input, for `Argb32` and for an indexed depth whose colours fit, and to the reduced image otherwise; `Auto` writes `Rgb24` for an opaque image and `Argb32` otherwise; the header sizes are those of §5.
A19. [test, high] An ICO encode of four frames writes four entries in the order given, PNG entries at and over `PngThreshold` and BMP entries with AND masks below it (BMP entries only when `PngThreshold` is null), and decodes back to the frames, exactly at `Argb32` and matched through `IconEntry.Frame`, since a decode reorders them; a CUR encode writes each hotspot.
A20. [test, high] TGA encodes at each `Kind` from the input that kind takes (§5), with and without `Rle` and `BottomUp`, and PNM encodes at each `Format`, plain and raw, at 8 and 16 bits and float, decode back to the input exactly on every lossless path; a `ColorMapped8` encode of more than 256 colours with alpha below 255 writes 24-bit entries and decodes opaque, and one of at most 256 RGBA colours writes 32-bit entries and decodes exactly; a plain PNM has no line over 70 characters.
A21. [test, high] A QOI encode equals `qoi.h`'s `qoi_encode` byte for byte on every case of `conformance/qoi-encode`, and decodes back to the input.
A22. [test, high] Every case of the five encode corpora encodes to its recorded SHA-256 on every leg that runs it, and each `references=<format>-encode` dispatch passes the checks of §6.
A23. [test, neg, high] Each options record refuses an undefined enum value and an out-of-range number with `ArgumentOutOfRangeException`; each `Encode` refuses a frame outside `EncodeFormats`, an empty sequence, `Rle` with a depth that has none, a `Format` the input cannot fill, a TGA gray kind given colour input or a colour kind given gray input, an icon frame with a side over 256, a hotspot outside its frame and several frames to a single-frame codec with `ArgumentException`, and writes nothing.
A24. [test, high] One instance of each codec decoding 8 different corpus files on parallel threads returns the same pixels as decoding them one by one.
A25. [test, high] Fuzz targets `bmp-decode`, `ico-decode`, `tga-decode`, `pnm-decode` and `qoi-decode` are registered, each seeded from its corpus plus its measured worst-case seed, whose instrumented run takes under 2 seconds; a test replays every undamaged seed of each target and fails unless it reaches a decode (`tga-decode` through `SniffWithHint`); the ledger holds a clean campaign of at least 61 minutes per target on the epic's final code, and `tools/gates/fuzz_floor.py` prints `fuzz floor: met`.
A26. [test, high] The eight bench rows of Decision 13 run in a `bench=true` dispatch against their natives with `compare` `exact`, and the existing rows still run.
A27. [test, medium] `GifQuantizerKind` and `GifDither` are replaced by `PaletteQuantizer` and `PaletteDither` in `Darkraise.Imaging.Codecs`, which the GIF, BMP, ICO, CUR and TGA options all use; a GIF encode gives the same bytes before and after (the `conformance/gif-encode` hashes are unchanged). Q: replace the two GIF enums with shared ones (one more `gif-decode` campaign and a rename in an API no release holds), or keep them and type the new options with the GIF enums?
A28. [test, high] `darkraise-aot` runs the five new codec checks under `--expect v128` and `--expect v128,v256` with `--minimum-expected-checks 116`, and `ModuleGuardTests` passes.
A29. [test, neg, high] The change adds no project (gate 2) and no native import (`CorePortabilityTests`), and the core builds with zero warnings at `latest-recommended`.
A30. [test, high] Every new public type and member is XML-documented with CS1591 an error, and the five README sections of §8 each hold a sample equal to a test's body (gate 8).
A31. [test, high] On Linux, `DocumentManager` opens a file of each format, a four-image ICO as its frame 0 with one `FirstFrameOnly` warning, and a truncated BMP with a `RecoveredCorruptData` warning whose text contains `bmp.truncated`.
A32. [test, high] On a `windows=true` dispatch, the Win32UI suite passes with only the tests §7 names changed, and `BmpWicParityTests` holds every file on which WIC and the new rules agree plus the named list of those on which they differ.
A33. [test, high] The file holding the QOI port carries an origin header naming `qoi.h`, its pinned commit and the owner's attestation, `THIRD-PARTY-NOTICES.md` lists it, and `PortedFileHeaderTests` passes.
A34. [test, neg, high] An encode that throws for an invalid option or frame leaves its output stream empty, for every codec.
A35. [test, high] Each codec's `Format` holds the id, extensions and MIME types of §2's table, and `CodecRegistry.CreateDefault()` finds each codec by its id and by each of its extensions.
A36. [test, high] Read as bytes, a BMP RLE encode holds no delta escape and ends each row with an end-of-line code and the image with an end-of-bitmap code; a TGA RLE encode holds no packet that crosses a row end or exceeds 128 pixels; every TGA encode ends with a TGA 2.0 footer, and a `TrueColor32` or `GrayAlpha16` encode holds an extension area whose attributes type is 3.
A37. [test, high] `IconDirectory.Read` reports each entry's decoded size (the bitmap header's or the `IHDR`'s when the directory's bytes differ); `Decode` of a smaller icon frame with a `Region` inside that frame delivers the region's pixels, and with a region that misses the frame throws `ArgumentOutOfRangeException`; `DecodeFrames` with a region inside frame 0 that misses a smaller later frame throws it after delivering the earlier frames.
A38. [test, neg, high] A `BI_PNG` or `BI_JPEG` BMP whose payload size differs from its header's fails with `MalformedFileException` from both `Identify` and `Decode`; a caller's `TargetSize` does not reach a JPEG payload (the decode delivers the header's size); a truncated JPEG payload decodes with `jpeg.truncated`, which `Identify` does not report; an icon PNG entry whose `IHDR` reads but whose data is corrupt fails that frame's decode with `PngCodec`'s exception after `DecodeFrames` delivered the frames before it.

## Riskiest assumption

That the per-format references can serve as oracles: that libnsbmp decodes the BMP and ICO variants of §1 and the
damaged files rather than refusing them, that it agrees with bmpsuite's own reference images on the `g/` files, that
stb_image and libnetpbm follow the expected answers of lists T and N, and that the BMP files whose pixels change
from today's WIC rules are few enough to rule on one by one. If libnsbmp refuses much of the list (OS/2 2.x headers,
RLE24, 2-bit, embedded PNG and JPEG are the likely gaps; inference), those rows are covered only by bmpsuite's
reference images and hand-computed tests, and a second BMP reference may be needed. Evidence so far (web search,
2026-12-07): libnsbmp is NetSurf's MIT decoder for BMP and ICO, packaged at 0.1.7; bmpsuite 2.8 sorts its files into
`g/`, `q/`, `b/` and `x/`, its images are public domain, and Firefox's reftests pair its files with reference PNGs;
`qoi.h` is QOI's MIT reference implementation. Whether each reference handles each row is unverified — the plan's
first task verifies it, records every row and stops for the owner on any that differs, and always on the list of
BMP test files whose outcome changes (Decision 12), before a decoder is written.

## Critic findings

The architecture critic (`dforge:judge-opus`, 2026-12-07): 0 Blocker, 7 High, 6 Medium, 7 Nit.

- **High, answered: icon frames of different sizes and `Region`.** The contract is now stated (Decision 8, §2
  `IconEntry`'s decoded size, §3 Icon frames, A37, the `ico-decode` region mode): a region is in the frame's own
  coordinates and the codec treats a miss as `GifCodec` does. The design stands on one point:
  `CodecRegistry.DecodeRegion` keeps checking against frame 0's size. No caller decodes a region of a later icon
  frame, the fix is a per-frame size the registry cannot get from the frozen `ImageInfo`, and TIFF pages (M5) need
  the same thing, so it is a deferred register row and not a one-format interface now.
- **High, fixed: a truncated one-image icon was refused.** A BMP entry cut inside its rows or mask is recovered
  (§3 Icon entries, A11). A truncated PNG entry is still dropped, because `PngCodec` refuses a truncated PNG and
  `Codecs/Png/` is frozen (A12).
- **High, answered: no engine export for the new formats.** Decision 11 now says so and why: the two earlier
  epics mapped options records that already existed, these formats have none, and the engine's export of every
  format is R56 in M5 (register #4). A deferred row names it; Decision 10's unreachable `Preserve` sentence is
  gone.
- **High, fixed: `tga-decode` would return before decoding.** It asks `SniffWithHint`, and a seed-replay test
  fails unless every undamaged seed of each target reaches a decode (§4, A25).
- **High, fixed: icon `Identify` quadratic on overlapping PNG entries.** The walk reads 33 bytes of a PNG entry
  and never `PngCodec.Identify`; the kept entries' byte lengths sum to at most the file's length (§3 list I (g),
  §4, A13).
- **High, fixed: nested PNG and JPEG payloads undefined.** §3 Nested payloads and list I (g) and (h) give the size
  rule, the request, the warnings and the failure outcome (A38).
- **High, fixed: an undamaged case the reference refuses.** §6 decides it now: the generator's pixels, a second
  pinned decoder where there is one, `oracle: "generator"` in the manifest and a `generatorOracle` entry in
  `source.json`; the first task stops past a quarter of a corpus or for a group only the generator vouches for.
  List T (b) is expected to differ from stb_image.
- Medium, fixed: the OS/2 and Windows compression values are told apart by list B (j), and §7 names the test row
  that changes.
- Medium, fixed: an all-zero BMP alpha channel has an expected answer (list B (k)).
- Medium, fixed: the shared palette entry point's inputs, the transparent slot and each format's exact-palette
  comparison are stated (§5).
- Medium, fixed: TGA's gray kinds take gray input only (§2 `EncodeFormats`, §5, A20, A23).
- Medium, fixed: `ico-decode` lists `Codecs/Ico/` and `Codecs/Bmp/` (§4).
- Medium, fixed: A3, A11 and A12 reworded; A35 (format table) and A36 (encoder bytes) added. The CHANGELOG has no
  statement: a test of it would only pin wording.
- Nit, kept: a premultiplied TGA (attributes type 4) is reported as straight alpha.
- Nit, fixed: `PngThreshold` is `int?`, null for no PNG entry.
- Nit, fixed: the README says a decode and re-encode reorders an icon's entries (§8).
- Nit, fixed: BMP `Identify` reads the ICC profile (Decision 10).
- Nit, fixed: the CHANGELOG lists list B (b) and (c) under Changed (§7).
- Nit, fixed: warning messages name the byte offset and the icon entry (§2, A11).
- Nit, deferred: `ImageInfo.Warnings`' stale XML doc (Decision 15).

## Review rulings

Fable's spec review (`dforge:judge-fable`, round 1, 2026-12-07): 33 rulings, none undecided, one High (ruling 2).

- 1. Decisions 1 and 2 — stand: the branch starts at `7366ff5fb`, over the merge `92f3510b2`.
- 2. Decision 3 against Decision 12, §7 and §10 (1) — High, applied: the first task always stops for the owner with the list of BMP test files whose pixels change, and §7's test and CHANGELOG changes follow that ruling.
- 3. Decision 3 against §6's pins — stands; the pin sentence now builds `pfmtopam` if PFM needs it.
- 4. Decision 4 against §3 Recovery — stands; `pnm.corrupt-sample` is added once, an icon warns per entry, and only a palette cut by the end of the file is refused.
- 5. `bmp.corrupt-rle` and `tga.corrupt-rle` — applied: each is defined by its one geometric anomaly in §3, and A11 names those inputs.
- 6. A truncated PNG entry dropped, a truncated BMP entry recovered — stands; Decision 15 lists PNG payload recovery as an exception to Decision 4 with a deferred register row.
- 7. Decision 5 against §5 — carried out; §5 says `TrueColor16` and `TrueColor24` drop alpha and that 5 and 6-bit reductions keep the top bits.
- 8. Critic High 1, icon frames and `Region` — the answer holds: the registry keeps its frame-0 check; the register row, the README and XML doc sentence and A37's `DecodeFrames` case are added.
- 9. Critic High 2, a truncated one-image icon — fixed for a BMP entry; the PNG half stands by ruling 6.
- 10. Critic High 3, engine export — the answer holds: R56, M5 register #4; the register row names the mapping, and Decision 11 cites `ExportSettings.FormatIdOf`.
- 11. Critic High 4, `tga-decode` — fixed by `SniffWithHint` and A25's seed replay.
- 12. Critic High 5, icon `Identify` and the byte-length cap — fixed and sound; §3 now reads every entry through the slice of its own byte range and checks the `IHDR` size with `CheckImage`.
- 13. Critic High 6, nested payloads — fixed; a payload's metadata and orientation are not reported and an APNG payload gives its frame 0.
- 14. Critic High 7, a case the reference refuses — fixed for the decode corpora, with rulings 15 to 17.
- 15. §6 fallback wording — applied: the case stays in the manifest with `oracle: "generator"` and `source.json` lists it under `generatorOracle`; one register row per reference gap.
- 16. §6 encode corpora — applied: an output of a reference-gap variant is checked by a second pinned decoder or by the managed round trip.
- 17. The quarter-of-a-corpus stop — kept, and the first task also stops when a manifest group has no case checked by anything but the generator.
- 18. Decision 6 — sound.
- 19. Decision 7 — sound; A9 says "the stored values in host byte order".
- 20. Decision 8 apart from the order — sound; `IconEntry.BitsPerPixel` comes from the bitmap header or `IHDR`, and `ImageInfo.BitsPerSample` is frame 0's.
- 21. Decision 9 apart from the rename — sound; the shared entry point is a new file under `Codecs/`, outside `Codecs/Gif/`.
- 22. Decision 10 — sound; an ICC profile not wholly inside the file is not reported, without a warning.
- 23. Lists B (f), B (g) and T (d) — applied: each has today's rule as its expected answer.
- 24. List T (b) — the rule stands; Decision 12 names it as a difference from stb_image decided by this spec.
- 25. A damaged case the reference decodes to other pixels — applied: a difference Decision 4 ruled, `excluded`, no stop.
- 26. TGA 5-bit widening — applied: list T (h), as stb_image widens, quoted by the first task.
- 27. The PNM reference tool — applied: it scales to the delivered depth before writing the canonical PAM.
- 28. Decision 13 — sound.
- 29. Decision 14 — sound.
- 30. Decision 15 and the register — applied: the register gains the four deferred rows the spec names.
- 31. List B (k) — stands; an owner ruling for opaque would also need an exception in §5 and A18.
- 32. TGA `ColorMapped8` dropping alpha when the colours do not fit — stands; A20 tests both paths and the XML doc says so.
- 33. A1 to A38 — no further contradiction; A8, A14, A15, A18 and A19 reworded.

Round 2 (2026-12-07) checked the answer to ruling 2 alone: closed, 0 Blocker and 0 High open. Its two nits are
applied (Decision 12 says "expected outcome", the Riskiest assumption names both stops), and §7 names the rows
`(40, 2, BiRgb)` and `(40, 32, 6)`, with list B (j) gaining compression 6.
