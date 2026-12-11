# JPEG codec — design

**Written 2026-12-01.** M2 epic #1 of the portable media stack
(`docs/dforge/specs/2026-11-24-portable-media-stack-design.md`: R15 decode, R16 encode; R2 untrusted input, R3 fuzz,
R4 speed, R5 conformance, R6 ported code, R7 documentation). darkraise-framework at `630f66b15`.

**Execution strategy:** sequential — inline execution

**Depth:** full — risk,new-subsystem

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-12-01).

1. **Process.** "Full dforge flow (Recommended)".
2. **M1 branch.** Asked whether `feat/m1-close` may be merged into local `master` before this epic's branch is cut.
   Answer: "Yes, merge it locally (Recommended)". Done: `master` at `630f66b15`.
3. **Scaled-decode API (the approach).** Asked: a target-size hint on `DecodeRequest`, an explicit scale factor on
   `DecodeRequest`, or a JPEG-only method with no shared API change (the do-less option). Answer: **"Target-size hint
   (Recommended)"**: `DecodeRequest.TargetSize`; the codec decodes at its smallest native scale that still covers the
   target and reports the size it chose; codecs that cannot scale ignore it (§2.2).
4. **Conformance corpus.** Asked: a generated matrix plus a public real-world set, the generated matrix only, or the
   generated matrix plus the ITU T.83 streams. Answer: **"Generated + real-world set (Recommended)"**: a generator on
   libjpeg-turbo covering every R15 mode, libjpeg-turbo's `testimages`, and a public real-world quirk set (§6).
5. **Encoder oracle.** Asked: byte-identical to libjpeg-turbo, or round-trip quality bounds. Answer:
   **"Byte-identical to libjpeg-turbo (Recommended)"**: for the same pixels, options and metadata the whole file equals
   libjpeg-turbo's byte for byte (§5).

13. **A18, Windows exports.** Asked at the spec review whether the JPEG export goldens may be re-pinned to the managed
    encoder's output. Answer: **"Right"**: A18 is confirmed and Decision 7 stands.
14. **Storage of the nightly corpus.** Asked at the spec review how the Windows jobs should treat the large nightly
    corpus; the owner asked back "Could we let the CI download the corpus, instead of commit it via LFS?". Then asked:
    regenerate in CI with hashes in git, LFS with Windows on the commit set, or LFS with Windows running all. Answer:
    **"Regenerate in CI, hashes in git (Recommended)"** (§6).

Early CI: reference dispatches only — consented 2026-12-01 (the branch is pushed early only when a `references=jpeg*`
dispatch needs it; everything else is pushed once at the end)

Finish: keep

Worktree: in-place

Rulings made while writing, not asked (the critic and Fable check them):

6. **Reference version.** libjpeg-turbo `3.1.4.1`, the release M1 ported the transforms and colour kernels from
   (`THIRD-PARTY-NOTICES.md`, section libjpeg-turbo). The decode reference is its library with djpeg's defaults: the
   accurate integer IDCT (`JDCT_ISLOW`), fancy upsampling on, block smoothing on, no colour quantization.
7. **Windows routing.** `JpegCodec` joins `CodecRegistry.CreateDefault()` at `CodecPriority.Default`.
   `AddWindowsCodecs()` skips a WIC codec when the builder already holds a codec of its id that can do everything it
   can (`src/Darkraise.Win32UI/Imaging/WindowsCodecs.cs:11-12, 22-27`), and `WicJpegCodec` declares the same
   `Decode | Encode`, so WIC JPEG is no longer registered at all. On Windows the engine opens and exports JPEG through
   the managed codec from this epic on; a host that wants WIC JPEG adds `new WicJpegCodec()` itself at a priority above
   `CodecPriority.Default`, which is the opt-in R56 (M5) names. The registry never falls back to a second codec of the
   same id (`CodecRegistry.cs:239-241`), so files the managed codec refuses (§1 Out: hierarchical, two components, more
   than four) lose the decoder they had on Windows; no corpus or test file is of those kinds. Three texts this makes
   false are corrected in the epic: `AddWindowsCodecs`' XML doc (`WindowsCodecs.cs:10-12`), `CreateDefault`'s
   (`CodecRegistry.cs:30`), and CLAUDE.md's principle 1a and CI paragraph. This ruling stands or falls with the owner's
   answer to A18.
8. **IPTC in JPEG.** `ImageMetadata.Iptc` holds bare IPTC-IIM datasets (the convention `DfpWriter` documents). The
   codec reads them from, and writes them into, resource `0x0404` of an APP13 `Photoshop 3.0` 8BIM block. The WIC
   encoder carried IPTC (codec architecture A14), so the managed encoder carries it too, beyond R16's EXIF, ICC and XMP.
9. **New limits.** `DecodeLimits` gains `MaxMetadataBytes` (default 16 MiB, today's PNG constant) and `MaxScans`
   (default 1,000). `MaxMetadataBytes` is "the most metadata bytes (ICC, EXIF, XMP and IPTC together, as kept) a decode
   holds from one file": only blocks the codec keeps are charged, a skipped APPn costs nothing, ICC is charged at its
   assembled size and APP13 at its concatenated size, and going over refuses the file with
   `ImageLimitExceededException`. The PNG epic's untrusted-input row (M2 register #12, whose note carries this
   definition) adopts the member instead of adding its own, or records its exception (PNG drops an oversize chunk
   silently today, `PngChunkReader.cs:170, 417-418`); whichever epic merges first adds it and the other merges
   `master` (gate 1).
10. **Sample depth.** Precision `p` of 8 or less yields 8-bit samples, above 8 yields 16-bit samples; values are widened
    to the full range by bit replication (the top bits repeated into the low bits), and `ImageInfo.BitsPerSample`
    reports `p`. The conformance reference widens the same way.
11. **CMYK.** A four-component file decodes to `Cmyk8` or `Cmyk16` with the stored values, YCCK converted to CMYK
    (`JpegColor.YcckToCmyk`); `PixelFormat.Inverted` is true when an Adobe APP14 marker is present, the convention of
    Photoshop-written files.
12. **Bench follow-ups.** This epic adds benchmark rows, so it takes M2 register #11 (bench #5 and #16 C17) unless the
    PNG epic merges first with them done.

## 1. Scope

In:

- **Decode (R15):** sequential DCT at 8 and 12 bit with Huffman or arithmetic coding (SOF0, SOF1, SOF2 Huffman;
  SOF9, SOF10 arithmetic), progressive (SOF2, SOF10), lossless (SOF3; predictors 1-7, point transform, 2-16
  bit; SOF11 arithmetic lossless is refused, as libjpeg-turbo 3.1.4.1 refuses it, ruling t17-sof11), one to four components with any sampling factors libjpeg-turbo accepts, Adobe RGB, CMYK and YCCK, restart
  markers, scaled decode at 1/2, 1/4 and 1/8, truncated and corrupt entropy data recovered as libjpeg-turbo recovers it,
  with a warning.
- **Identify:** dimensions, pixel format, precision, EXIF orientation, ICC, EXIF, XMP and IPTC without decoding scans.
- **Encode (R16):** baseline sequential and progressive, 8 bit, quality 1-100, 4:4:4, 4:2:2 and 4:2:0, grayscale,
  standard or optimized Huffman tables, EXIF, ICC, XMP and IPTC carried.
- **Registry:** `JpegCodec` in `CodecRegistry.CreateDefault()`.
- **Programme duties:** the `conformance/jpeg` and encode corpora (R5), a fuzz target (R3), benchmark rows (R4), a
  NativeAOT check (R58), documentation (R7), origin headers (R6).

Out (each refused as stated, or simply not offered):

- Hierarchical JPEG (SOF5-SOF7, SOF13-SOF15), DNL markers, two components or more than four: refused with
  `UnsupportedFormatException`. libjpeg-turbo decodes two-component and five-plus files, but `jpeg_reference.c` exits 2
  for them, so such a file is a `refuse` row. Lossless files that need a YCbCr or YCCK conversion are refused at
  every precision, as the reference refuses them (libjpeg-turbo's `jdcolor.c` allows no colour conversion in lossless
  mode, `JERR_CONVERSION_NOTIMPL`; Task 17 and 18 rulings). Every other error
  exit on the ported decode path is a `MalformedFileException` or `UnsupportedFormatException` where the reference
  errors too; the decoder refuses more than the reference only through `DecodeLimits` and the scan-work budget (§4).
- A file averaging more than 64 scan passes per block is refused although the reference decodes it (§4).
- Arithmetic, lossless, 12-bit, CMYK and restart-marker encode; extended XMP (over 65,502 bytes); the multi-picture
  format (`FrameCount` is 1); decoding EXIF thumbnails (they stay inside the EXIF bytes); lossless transforms
  (`jpegtran`); metadata write-back without recompression (R34's epic).
- Decode options other than djpeg's defaults: no fast or float IDCT, no plain upsampling, no colour quantization.
- `CodecCapabilities.NativeRegionDecode` and planar YCbCr output: `DecodeRegion` uses the interface's default
  (`RegionSink`).

## 2. Public API

### 2.1 The codec

`Darkraise.Imaging.Codecs.Jpeg.JpegCodec`, `public sealed`, stateless and safe to call concurrently:

- `Format`: id `jpeg`, extensions `.jpg`, `.jpeg`, `.jpe`, `.jfif`; `Sniff`: `FF D8 FF`.
- `Capabilities`: `Decode | Encode`. `MetadataSupport`: `IccProfile | Exif | Xmp | Iptc`.
- `EncodeFormats`: `Gray8`, `Rgb8`, `Rgba8`, `Bgra8`. Alpha is ignored, as the WIC encoder ignores it.
- Decode output: precision 8 or less gives `Gray8`, `Rgb8` or `Cmyk8`; above 8 gives `Gray16`, `Rgb16` or `Cmyk16`
  (Decision 10). A sink implementing `IFormatChoosingSink` is offered only that native format.

`JpegEncoderOptions` (existing: `Quality` 1-100 default 90, `Subsampling` default 4:2:0) gains
`Progressive` (default false) and `OptimizeHuffman` (default false). Progressive encode always uses optimized tables,
as libjpeg-turbo forces (`jcmaster.c`), whatever `OptimizeHuffman` says.

### 2.2 Shared codec API

- **`DecodeRequest.TargetSize`** (`SizeI?`, default null). A codec that can decode at reduced scales picks the largest
  denominator `d` it supports such that `ceil(W/d) >= TargetSize.Width` and `ceil(H/d) >= TargetSize.Height`; JPEG
  supports `d` in {1, 2, 4, 8}. `ImageHeader.Size` and `Extent` describe the decoded (scaled) image; the returned
  `ImageInfo` still reports the stored size, as `Identify` would. A codec that cannot scale ignores the field. A width or
  height below 1 throws `ArgumentOutOfRangeException` when the request is built.
  `CodecRegistry` and `JpegCodec` refuse a request carrying both `Region` and `TargetSize` with `ArgumentException`.
  `TargetSize` is in stored coordinates, before orientation: a caller working in display space swaps the axes for
  EXIF orientations 5-8 (stated in the property's XML doc). Lossless files (SOF3) ignore `TargetSize` and
  decode at full size, as libjpeg-turbo has no scaled lossless decode (`jdmaster.c`; the reference build confirms it).
  Orientation is reported, never applied, as today. Two documented contracts change with it: `ImageHeader.Size`
  becomes "the decoded size: the stored size, or the scaled size a `TargetSize` chose", `ImageHeader.Extent` is "in
  decoded coordinates", and `IImageCodec.Decode` "returns what `Identify` would, plus the warnings of the decode".
  Because every `d` covers a tiny target, a `TargetSize` decodes at full size only when it is wider than `ceil(W/2)` or
  taller than `ceil(H/2)`.
- **`ImageInfo.Warnings`** (`IReadOnlyList<DecodeWarning>`, default empty) and **`DecodeWarning`**, a public sealed
  record of `Code` and `Message`. JPEG codes: `jpeg.truncated` (the input ended before an EOI marker, anywhere after
  the first SOS header; recoveries that follow the virtual EOI add no warning) and `jpeg.corrupt-data` (a data warning
  libjpeg-turbo recovers from: extraneous bytes before a marker, a marker hit inside a scan, a bad Huffman or
  arithmetic code, a restart resync, a bogus progression, a non-sequential restart). An unknown JFIF version or Adobe
  transform adds no warning. Each code appears at most once per decode. `Identify` returns none.
- **`DecodeLimits.MaxMetadataBytes`** and **`DecodeLimits.MaxScans`** (Decision 9).

## 3. Decoder

Internal units in `src/Darkraise/Imaging/Codecs/Jpeg/`, each with one job, ported from libjpeg-turbo 3.1.4.1 where a
file of it exists (origin headers per R6):

| Unit | Job | Ported from |
|---|---|---|
| `JpegMarkerReader` | walks segments; parses SOF, DHT, DAC, DQT, DRI, SOS, APPn, COM; collects metadata under `MaxMetadataBytes`; resyncs as libjpeg does | `jdmarker.c` |
| `JpegFrame`, `JpegComponent`, `JpegScan` | the parsed frame, components, tables and scan header | `jpeglib.h` structs |
| `JpegColorSpaceRules` | infers the colour space from JFIF, Adobe APP14 and component ids | `jdapimin.c` `default_decompress_parms` |
| `HuffmanScanDecoder` | sequential and progressive Huffman (DC/AC first and refine, EOB runs) over `MsbBitReader`, with `jdhuff.c`'s derived table and slow path ported so an unassigned code yields and consumes what `jpeg_huff_decode` does; `HuffmanDecodeTable`, which throws on such a code (`HuffmanDecodeTable.cs:142-145`), is not used here | `jdhuff.c`, `jdphuff.c` |
| `ArithmeticScanDecoder` | sequential and progressive arithmetic decoding over `QmDecoder` | `jdarith.c` |
| `LosslessScanDecoder` | lossless differences, predictors 1-7, point transform, undifferencing | `jdlossls.c`, `jddiffct.c` |
| `JpegCoefficientStore` | one MCU row (single-scan) or the whole image's coefficients (multi-scan, size-checked first); block smoothing for incomplete progressive coefficients | `jdcoefct.c` |
| `JpegOutputStage` | per-component scaled IDCT sizes, upsampling with context rows, colour conversion, sample widening, rows to the sink in bands | `jdmaster.c`, `jdmainct.c`, `jdsample.c`, `jdcolor.c` |

The IDCT, upsampling and colour kernels are M1's (`Imaging/Codecs/Dct`, `Imaging/Pixels/JpegColor`,
`JpegResample`), already bit-exact with libjpeg-turbo's C code within the coefficient bound B of the shared-primitives
spec (decision 11). Component IDCT sizes follow `jdmaster.c`: with fancy upsampling each component's DCT scaled size
doubles while it fits in 8 and the sampling factors divide, so a 4:2:0 file at 1/2 decodes chroma at 8×8 with no
upsampling; every size needed is 1, 2, 4 or 8, which M1 provides.

**Input.** `Decode` reads the whole source into one array before parsing: its length is checked against
`MaxInputBytes` and `Array.MaxLength` first (over either is `ImageLimitExceededException`), and the span-based
`MsbBitReader` and `QmDecoder` run over it, so marker detection, restart resync and the zero fill at a premature end
never meet a window edge. A JPEG file is a small fraction of its decoded pixels, so this costs little: the peak of a
single-scan sequential decode is the input plus one MCU row of coefficients and output rows; a multi-scan decode adds
the coefficient store (§4). `Identify` reads segments through `IByteSource` without the copy.

**Segments.** Duplicates resolve as `jdmarker.c` resolves them for APP0 and APP14 (they decide the colour space); the
first EXIF APP1 and the first standard XMP APP1 win and later ones are ignored; ICC chunks are gathered by sequence
number; APP13 segments are concatenated before their 8BIM resources are parsed, so IPTC split across segments, as
Photoshop writes it, is read whole. Every `MalformedFileException` and `UnsupportedFormatException` message names the
marker and its byte offset.

**Data flow.** `Identify` runs the marker reader up to the first SOS header and stops. `Decode` reads the frame, checks
the limits (§4), then: a single-scan sequential file decodes one MCU row at a time straight to the output stage; a
multi-scan file (progressive, or sequential with several scans) decodes every scan into the coefficient store, then
runs one output pass. Rows reach the sink in bands of one MCU row, top to bottom.

**Truncation and corrupt data.** The decoder reproduces libjpeg-turbo's recovery so its pixels equal djpeg's: at a
premature end it inserts a virtual EOI and treats the rest of the entropy data as zeros (`jdhuff.c`
`insufficient_data`), so every row is still delivered; a marker met inside a scan, a missing restart marker or bytes
before a marker are handled as `jdmarker.c` handles them (`next_marker`, `read_restart_marker`,
`jpeg_resync_to_restart`). After `insufficient_data` the remaining MCUs of the restart interval are skipped, not decoded
from the zero bits `MsbBitReader` supplies. An unassigned Huffman code and a bad arithmetic code recover as
`jpeg_huff_decode` and `jdarith.c` do. Each recovery adds its warning (§2.2). A file cut inside or before its first
SOS header fails with `MalformedFileException`; a file cut right after that header is a corpus row and follows the
manifest (expected, by inference: the reference decodes it, so it decodes with `jpeg.truncated`).

## 4. Untrusted input (R2, gate 7)

- At SOF, before any allocation sized by the image: `DecodeLimits.CheckImage` on the stored size.
- At SOF, the bytes the decode delivers (decoded width × height × channels × sample bytes) against
  `MaxDecompressedBytes`, as PNG checks them (`PngCodec.cs:81-85`).
- Before allocating the multi-scan coefficient store: its byte size (blocks per component × 64 × 2 bytes, summed)
  against `MaxDecompressedBytes`; over the cap is `ImageLimitExceededException`.
- Each APPn block is added to a running metadata total checked against `MaxMetadataBytes` before it is copied; ICC
  chunks are kept only when their sequence numbers form a complete set, as `jpeg_read_icc_profile` requires.
- The scan count is checked against `MaxScans` at each SOS. The count alone does not bound the work, since a scan of
  a few bytes (one EOB run) still visits every block of its components; so each scan's block count is also charged to
  a scan-work budget of 64 block visits per block of the frame (a named internal constant), and a scan that would
  exceed it is `ImageLimitExceededException`. A conformant progressive file uses about 10 visits per block (libjpeg's
  simple progression has 10 scans over at most three components). The corpus task counts passes per block for every
  corpus file; if a `testimages` or real-world file exceeds 64, the constant is raised before the decoder is built,
  never the file dropped.
- `CancellationToken`: checked once per segment in the marker walk, once per MCU row in every scan and in the output
  pass.
- Malformed input fails only with `MalformedFileException`; unsupported features with `UnsupportedFormatException`;
  limits with `ImageLimitExceededException`. Table and component indices are validated when a table or scan header is
  read, so no later array access can go out of range.

## 5. Encoder

A port of libjpeg-turbo's compressor path with `jpeg_set_defaults` and the options of §2.1 (`jcparam.c` quality
scaling with `force_baseline`, `jcsample.c` downsampling, `jccolor.c`, `jcdctmgr.c` with the islow FDCT, `jchuff.c`,
`jcphuff.c` with `jpeg_simple_progression`, `jcmarker.c`, `jcicc.c`), using M1's FDCT, quantizer, colour and
downsampling kernels, plus `jcprepct.c`, `jccoefct.c` and `jcmaster.c` (edge expansion and dummy blocks decide the
bytes at sizes such as 7×3 and 17×9). Optimized tables come from a port of `jchuff.c`'s `jpeg_gen_optimal_table`, not
from `HuffmanCodeBuilder.BuildLengths`, whose package-merge tie-breaks give different lengths
(`HuffmanCodeBuilder.cs:9-11`). Units: `JpegEncoder` (pipeline), `HuffmanScanEncoder` (sequential and progressive,
statistics pass for optimized tables), `JpegMarkerWriter`.

**Orientation.** The engine bakes orientation into the pixels when it opens a file and exports with the
frame's `PixelBuffer.Orientation` (1 after an open), carrying the source's EXIF (`ExportService.cs:205-220`). As
`WicEncoder` does (`WicEncoder.cs:78-80, 188-203`), the encoder writes the frame's orientation into tag 0x0112 of the
carried EXIF's IFD0, exactly as follows:

1. Tag present in IFD0: overwrite its 12-byte entry in place as SHORT, count 1, value = orientation, in the block's
   byte order.
2. Tag absent and orientation 1: write the block unchanged (an absent tag means upright, so the engine, which always
   exports orientation 1, never grows a block and §7's size check before encoding stays sufficient).
3. Tag absent and orientation not 1: append a copy of IFD0 at the next even offset with the entry inserted in
   ascending tag order and the next-IFD field copied, repoint header bytes 4-7 to it, change nothing else; the
   65,527-byte limit applies after this.
4. No EXIF and orientation not 1: exactly these 26 bytes:
   `49 49 2A 00 08 00 00 00 01 00 12 01 03 00 01 00 00 00 <o> 00 00 00 00 00 00 00`.

An EXIF block that does not parse as a TIFF header and IFD0 is written unchanged, without the stamp. The four cases
have unit tests with their expected bytes written out; every metadata case of the encode corpus passes an EXIF block
whose 0x0112 already equals the frame's orientation, so the stamp is the identity there and the reference, which only
writes the block it is handed, stays comparable.

Markers in order: SOI, the JFIF APP0 that `jpeg_set_defaults` writes, then the metadata the caller passed in the order
EXIF (APP1 `Exif\0\0`), XMP (APP1 `http://ns.adobe.com/xap/1.0/\0`), ICC (APP2 chunks of at most 65,519 bytes),
IPTC (APP13, Decision 8), then the tables, frame and scans. The APP13 segment is `Photoshop 3.0\0` (14 bytes), `8BIM`,
`04 04`, `00 00` (empty name), a 4-byte big-endian length, the datasets, and one zero pad byte when the length is odd,
so one segment holds at most 65,506 bytes of datasets. EXIF over 65,527 bytes (after the stamp), XMP over 65,502 bytes,
IPTC over 65,506 bytes, an ICC profile over 16,707,345 bytes (255 chunks of 65,519), a frame outside `EncodeFormats`,
or more than one frame are refused with `ArgumentException` before any byte is written. The engine
never reaches that refusal for metadata: §7 drops an oversize block before encoding.

**Oracle.** `tools/conformance/jpeg_encode_reference.c` drives libjpeg-turbo 3.1.4.1 through the same calls
(`jpeg_set_defaults`, `jpeg_set_quality(q, TRUE)`, sampling factors, `jpeg_simple_progression`, `optimize_coding`,
`jpeg_write_marker` and `jpeg_write_icc_profile` in the order above). The managed output equals its output byte for
byte.

## 6. Conformance corpora (R5)

**Decode, two directories** in the existing layout of `tests/assets/verification/conformance/README.md`, because a
row's gate is its directory's one register asset (`ConformanceTests.cs:27`, `ConformanceManifestCheck.cs:80`) and LFS
is fetched per asset glob (`tools/lfs-include.py:35-36`): `conformance/jpeg` (asset `conformance.jpeg`, gate `commit`,
at most 2 MiB, every mode once, in LFS) and `conformance/jpeg-full` (asset `conformance.jpeg-full`, gate `nightly`, the
rest, **not stored**: Decision 14), each with its own `source.json` and `manifest.json`, both naming tolerance row
`conformance/jpeg`, generated by `references=jpeg` and `references=jpeg-full`.

**`jpeg-full` is regenerated, not stored.** Git holds its `source.json` and `manifest.json` only; the manifest records
the SHA-256 of every case and reference, as today. Its register asset has `storage: generated`, which `lfs-include.py`
never fetches. A `corpus=true` run on the pool (gate 6) runs a step before the tests that downloads the pinned sources,
builds the pinned libjpeg-turbo, regenerates the cases and references into a host cache keyed by the manifest's hash
(`${DARKRAISE_CORPUS_CACHE:-$HOME/.cache/darkraise-framework-corpus}`), refuses any file whose hash differs from the
manifest, and copies them into `conformance/jpeg-full/cases` and `references` in the checkout, which `.gitignore`
excludes, so `VerificationAssets.Path` reaches them unchanged. The conformance theory gains a third skip reason beside
"LFS object not fetched": a row whose file is absent is skipped with "corpus not generated" when
`DARKRAISE_CONFORMANCE_GATES` is unset, and fails with "corpus not generated" when the variable selects its gate. The
Windows and publish jobs run with the variable unset and never generate, so their `jpeg-full` rows skip and neither
workflow changes. A run depends on the pinned upstream URLs; the host cache serves repeat runs, and a source that
disappears is replaced by a mirror recorded in `source.json`. `generate.py`'s `FORMATS` entry names the tolerance row (derived from
the format name today, `generate.py:104`); `jpeg-full` names `conformance/jpeg` and shares `jpeg`'s reference tool and
build recipe. `tools/gates/conformance_pending.py` maps a directory to the codec folder of its own name when one
exists, otherwise to the folder named by the part before its first hyphen (so a later `jpeg-xl` directory beside a
`JpegXl` folder is not read as JPEG's); `touched()` uses the mapped folder (`conformance_pending.py:65-67`), so a change
under `Codecs/Jpeg/` touches `jpeg` and `jpeg-full`; a hyphenated directory with no folder for either name still exits
2; a test covers the mapping (gate 3 gives this to the epic that first breaks the naming). `conformance/jpeg-encode` is
outside gate 3 because it has no `manifest.json` and no `pending` field. Contents:

- **Generated matrix** from `tools/conformance/jpeg_generate.c` on libjpeg-turbo 3.1.4.1 over three source images (a photograph, a
  synthetic image of gradients and hard edges, a grayscale photograph), recorded in `source.json`:
  baseline and extended at qualities 10, 50, 90 and 100; 12-bit; progressive; arithmetic sequential and progressive;
  lossless with each predictor 1-7, point transforms 0 and 2, at precisions 2, 8, 12 and 16; sampling 4:4:4, 4:2:2,
  4:2:0, 4:4:0, 4:1:1 and odd combinations; grayscale; Adobe RGB; CMYK and YCCK with and without APP14; restart
  intervals; sizes 1×1, 7×3, 17×9 and one large photograph; each with ICC, EXIF, XMP and IPTC variants; truncated copies
  of several files at fixed fractions, inside the first SOS header and right after it; copies with a corrupted restart
  marker, with garbage before a marker, and with flipped bits in Huffman and arithmetic data (within B). Bounds: the
  matrix is a covering set (every value of every axis, plus the pairs entropy coding × sampling and mode × precision;
  metadata variants on one file per kind); matrix source images are at most 256×256; the large photograph is at most
  4 MP in at most 6 rows; both decode directories together hold at most 2,000 cases and 400 MiB of generated files. Rows of
  `conformance/jpeg` come from the sources cropped to at most 64×64 (a reference of at most 32 KiB); its "every mode
  once" is one row for each value of each axis of the matrix, no pairs, plus one scaled set, one truncated row of each
  kind and one row of each corruption kind; everything else, the pairs included, is in `conformance/jpeg-full`. Each
  `source.json` records which set it generates and its byte cap, and `generate.py` fails when the generated directory
  exceeds it. Scaled
  rows are written only for images whose three scales give three different sizes (larger side at least 5).
- **libjpeg-turbo `testimages`** (BSD-style and IJG licences).
- **A public real-world set**: image-rs `jpeg-decoder`'s reftest images (MIT/Apache-2.0). The corpus task checks each
  file's licence; a file of unclear licence is dropped and the drop is recorded in `source.json`.
- **Reference build.** The `references=jpeg` job builds libjpeg-turbo 3.1.4.1 from its pinned source archive
  (SHA-256 in `source.json`) with `-DWITH_SIMD=0`, because M1's kernels equal its C code, not its SIMD code
  (shared-primitives decision 11), and links `jpeg_reference.c`, `jpeg_generate.c` and `jpeg_encode_reference.c`
  against it statically. The manifest's `reference` block records that build. `generate.py` gains a per-format build
  recipe beside today's `pkg_config` one, and `source.json` becomes a list of sources for JPEG: the generator with its
  three source images and their licences, `testimages`, and the image-rs set, each with URL, SHA-256 and licence. The
  generator is deterministic (fixed seeds, outputs hashed into the manifest), so `references=jpeg:verify` reproduces the
  committed corpus. The per-case `decode` object has one member, `scale` (`"1/2"`, `"1/4"` or `"1/8"`); the runner turns
  scale 1/d into `TargetSize` = `ceil(W/d)` × `ceil(H/d)`. `generate.py`'s verify adds `decode` to its strict fields
  (`generate.py:28`) and `cmake` to the `--tools` line. The references job generates twice inside `timeout-minutes: 15`
  (`ci.yml:139`) and `generate.py` gives a build command 300 s (`generate.py:306`); the change that adds the
  libjpeg-turbo build raises whichever does not fit. The plan's first step checks `cmake` (references) and `nasm`
  (bench) on both pool hosts through `tools/ci-tool-check.sh`; a missing package is the owner's to install and blocks
  the riskiest-assumption task.
- **References** from `tools/conformance/jpeg_reference.c` (decode with djpeg's defaults, widen per Decision 10, write
  PAM). A three-component or grayscale decode is written `RGB_ALPHA`; a four-component one `CMYK` at `MAXVAL 65535`,
  with the stored values. The manifest gains an optional per-case `decode` object (`{"scale": "1/2"}`) for the scaled
  rows, which run djpeg's `-scale`; `ConformanceRunner` and `ConformanceManifestTests` learn the `CMYK` tuple type and
  the `decode` object. A file libjpeg-turbo errors on is a `refuse` row.
- **Tolerance:** zero on every row (`tolerances.json` row `conformance/jpeg`). Zero is stated for streams whose
  dequantized coefficients stay within the shared-primitives bound B (its decision 11); `jpeg_reference.c` reports a
  file that exceeds B, and such a file is left out of the corpus and listed in `source.json`, because no fixed-width
  port can equal the reference's platform-dependent arithmetic there.
- **Runs:** the `commit` directory's rows run on every push and in every Windows run; every row of both directories
  runs in gate 6's `corpus=true` dispatch, after the `jpeg-full` generation step. No `pending` mark may remain (gate 3).

**Encode, `conformance/jpeg-encode`:** source images (sizes 1×1, 7×3, 17×9, 33×65 and a photograph) × qualities 1, 25,
50, 75, 90, 95 and 100 × the three subsamplings and grayscale × {baseline, baseline optimized, progressive}, plus
metadata cases, with the reference encoder's outputs in LFS. Its manifest is `encode.json`, never `manifest.json`, so
no decode tool reads it as a decode corpus (`ConformanceTests.cs:52-54`, `ConformanceManifestCheck.cs:23-25`,
`conformance_pending.py:32` skip a directory without one).

- **Layout:** `source.json`, `encode.json`, `cases/` (source pixel files and metadata blocks) and `references/`
  (expected `.jpg` files), so the existing LFS rules (`.gitattributes:18-19`) and `generate.py`'s file comparison
  (`generate.py:240-244`) apply unchanged.
- **`encode.json`:** `schemaVersion` 1, the `reference` block of the decode manifest, `sources` (each `file` and
  `sha256`), and `cases` sorted by `id`: `id`, `source` (a `cases/*.pam`, `P7`, `MAXVAL 255`, `TUPLTYPE GRAYSCALE` or
  `RGB`), `quality`, `subsampling` (`4:4:4`, `4:2:2` or `4:2:0`; absent for a grayscale source), `mode` (`baseline`,
  `optimized` or `progressive`), `metadata` (optional `exif`, `xmp`, `icc`, `iptc`, each a `cases/` file),
  `orientation`, `expected` (`references/<id>.jpg`) and its `sha256`. `PamFile` gains the 8-bit `GRAYSCALE` and `RGB`
  tuple types (it accepts only 16-bit `RGB_ALPHA` today, `PamFile.cs:16-18`), and
  `tools/tests/test_conformance_attributes.py` globs `encode.json` beside `manifest.json`.
- **Generation:** by `references=jpeg-encode`, so it has a `source.json` (`ci.yml:153`) pinning the libjpeg-turbo
  archive and its source images with their licences. `generate.py` writes, loads and verifies `encode.json`
  (`generate.py:114, 281-283`; every case field is strict), and the references job's three `manifest.json` tests
  (`ci.yml:179, 193, 211`) accept either file name.
- **Runs:** it has its own loader, manifest check and byte-comparison theory, all carrying `Category=Conformance`, a
  register asset `conformance.jpeg-encode` at gate `commit`, and no `pending` field: a byte difference fails. The
  theory follows `DARKRAISE_CONFORMANCE_GATES` as `ConformanceRunner.Evaluate` does (`ConformanceRunner.cs:41-53`): a
  case of an unselected gate is skipped, a pointer file is skipped when the variable is unset and fails when it is set.
- **Bound:** the photograph is at most 256×256 and the directory at most 4 MiB (an estimate the first generation
  settles), enforced by the generator as in the decode directories.

References are generated by the `references=jpeg`, `references=jpeg-full` and `references=jpeg-encode` dispatches on the pool (`tools/conformance/generate.py`
extended for JPEG), never on this host.

## 7. Registry, Windows and existing tests

- `CodecRegistry.CreateDefault()` adds `JpegCodec`. Portable tests that assert "no JPEG codec off Windows"
  (`CodecRegistryResolutionTests`, the codec architecture's A1 case,
  `SystemCodecExportTests.Export_Jpeg_WithoutSystemCodecs_IsCodecUnavailable`) move to TIFF, which still has no
  portable codec, and the `Imaging/Codecs/Jpeg` allowlist entries (`ModuleGuardTests.cs:16`,
  `aot-matrix.acceptance.cs:1387`) are updated. The plan finds the rest by searching the portable suite for `jpeg`, not
  from this list.
- Win32UI tests that exercise WIC JPEG through the default registry (`SystemCodecOpenTests`, `RegistryOpenTests`,
  `RegistryExportTests`, `ExportServiceJpegTests`, `ExportGoldenTests`, `MetadataPreserveTests`,
  `CodecArchitectureAcceptanceTests`, `WicDecodeCodecTests`, `WicEncodeCodecTests`) are sorted into two groups: tests
  of WIC itself construct `WicJpegCodec` directly; tests of engine behaviour run on the managed codec, and the JPEG
  export goldens are re-pinned from its output. Tests that assert the registry holds a WIC JPEG codec change with
  Decision 7. The Windows suite runs on a `windows=true` dispatch before merge.
- **Warnings reach the user.** `DocumentManager` (open, `DocumentManager.Open.cs:260, 494-505`) and
  `PlacedSourceLoader` map each `DecodeWarning` of the decode's `ImageInfo` to an `ImportWarning` of a new kind
  `ImportWarningKind.RecoveredCorruptData`, whose text carries the code and message. `CodecRegistry.DecodeToBuffer`
  returns only a buffer; its XML doc states that it drops warnings, and a caller that needs them uses `Decode`.
- **Oversize metadata on export.** `ExportService` drops a block over the target codec's per-block limit before
  encoding and adds its existing `export.metadata-not-carried` warning naming the block and its size
  (`ExportService.cs:237-261`), so an ordinary document with a large XMP still exports. The limits come from the codec
  (an internal per-format table beside `MetadataSupport`).
- **Adjacent, not changed here:** `ExportService` builds `ImageMetadata` without `IccProfile` (`ExportService.cs:205-209`),
  so the encoder's ICC support is unreachable from the engine, as it was with WIC; register row 4 of this epic tracks
  the decision.

## 8. Benchmarks, fuzzing, NativeAOT, documentation

- **Rows** in `tests/Darkraise.Benchmarks/rows.json`, `bar` 2.0, `gated` false, `compare` `exact`: `jpeg.decode`
  (baseline 4:2:0 q90 photographs), `jpeg.decode.progressive`, `jpeg.decode.scaled8` (1/8), `jpeg.encode` (q90 4:2:0),
  `jpeg.encode.progressive`; corpus asset `benchmark.jpeg`; native side `tools/benchmarks/jpeg_bench.c` on libjpeg-turbo
  3.1.4.1 built from source with its SIMD on (the `rows.json` native recipe, `cmake` and `nasm` as its tools): the
  fair speed baseline. It is a separate build from the SIMD-off conformance reference; on the bench corpus's
  conformant photographs the two produce the same output, which the exact checksums confirm. With M2 register #11: each side's checksum covers its timed decode's own output and the two
  must match; the shared helpers move off `PngDecodeRow`.
- **Fuzz target** `jpeg-decode` (asset `fuzz.jpeg-decode`): `Identify`, a full decode and a 1/8 scaled decode of the
  input, seeded from `conformance/jpeg/cases` (fetched with `lfs-include.py --asset conformance.jpeg`; the fuzz job's two
  `png-decode` conditionals, `ci.yml:425, 442`, gain `jpeg-decode`), under `DecodeLimits` no larger than the PNG target's (16,384 per axis, 4,194,304
  pixels, 67,108,864 decompressed bytes; `PngDecodeTarget.cs:86-93`) with `MaxScans` 100, and `FuzzBudgets` derived
  from the worst case those limits allow. Gate 4 needs five campaigns of `fuzz_minutes=61`, not one: the epic edits
  `DecodeLimits.cs`, a source path of `png-decode`, `tiff-ifd`, `riff` and `isobmff` (`PngDecodeTarget.cs:26`,
  `TiffIfdTarget.cs:33`, `RiffTarget.cs:31`, `IsoBmffTarget.cs:58`), and `fuzz_floor.py:99` counts only ledger lines
  whose code hash matches HEAD. The campaigns run after the last merge of `master`.
- **NativeAOT:** a `jpeg` module check in `Darkraise.AotTests` (baseline, progressive, arithmetic, lossless and
  12-bit decode; baseline and progressive encode), passing `--expect v128` and `--expect v128,v256`.
- **Documentation:** the three texts of Decision 7; gate 3's "Why" in `docs/dforge/gates.md` and
  `tests/assets/verification/conformance/README.md` (one asset and one tolerance row per format, and no encode layout,
  stop being true); XML docs on every new public member (CS1591 an error in these folders), a JPEG section in
  `src/Darkraise/Imaging/README.md` with a sample held by a test (gate 8).

## 9. Testing

Unit tests per unit on hand-built streams (marker reader: every malformed segment kind; scan decoders: refinement and
EOB runs, arithmetic conditioning tables, each lossless predictor; colour-space rules; limits and cancellation), the
decode conformance theory, the encode byte-identity theory, round trips, and the Windows tests of §7. Concurrency: one
`JpegCodec` instance decodes several files on parallel threads with results equal to serial decodes. Cancellation
(A9): no sink or source callback runs during a scan of a multi-scan file, so the codec has an internal per-MCU-row hook
visible to the tests for the scan cases; the marker-walk case uses `Identify` over a source that cancels inside
`ReadAt`, and the output-pass case a sink that cancels in `WriteRows`.

## 10. Plan shape

Suggested cut for dforge:writing-plans: (1) corpus tools and references, marker reader, Huffman sequential decode,
output stage, registry entry; (2) progressive, arithmetic, lossless, 12-bit, smoothing, recovery, scaled decode and the
shared API; (3) encoder and encode corpus; (4) bench rows, fuzz target, NativeAOT check, Windows tests, documentation,
gates. Concurrent M2 epics touch the same shared files (`DecodeLimits`, `DecodeRequest`, `ImageInfo`,
`CodecRegistry.CreateDefault`, `rows.json`, `register.json`, the fuzz target list, `Darkraise.AotTests`); the branch
merges `master` before its gates (gate 1). The M2 register's open rows record that this epic owns
`DecodeRequest.TargetSize`, `ImageInfo.Warnings`/`DecodeWarning`, `DecodeLimits.MaxMetadataBytes` and `MaxScans`,
`ImportWarningKind.RecoveredCorruptData`, `generate.py`'s build recipes and source list, `ConformanceRunner`'s
`decode` object and CMYK tuple, and the `conformance_pending.py` mapping, and that any later change to
`DecodeLimits.cs` costs every fuzz target a new hour.

## Acceptance

A1. [test, high] Every `decode` row of `conformance/jpeg` (on every push) and `conformance/jpeg-full` (regenerated from its pinned sources, every file matching its manifest hash, in gate 6's `corpus=true` dispatch) decodes through `CodecRegistry.CreateDefault()` to samples equal to the reference's (zero tolerance), across baseline, 12-bit, progressive, lossless (predictors 1-7, point transforms, precisions 2-16), arithmetic sequential and progressive, every sampling combination in the corpus, grayscale, Adobe RGB, CMYK and YCCK, and restart intervals.
A2. [test, neg, high] Every `refuse` row fails with a `FileFormatException` subclass other than `CodecFaultException`, and no corpus or fuzz-seed input raises any other exception type.
A3. [test, high] For a DCT-based file with `TargetSize` set (stored coordinates), the decoder picks the largest `d` in {1, 2, 4, 8} with `ceil(W/d) >= TargetSize.Width` and `ceil(H/d) >= TargetSize.Height`, `ImageHeader.Size` is `ceil(W/d)` × `ceil(H/d)`, the returned `ImageInfo` reports the stored size, and the pixels equal the reference's `-scale 1/d` rows.
A4. [test, neg, high] A `TargetSize` of null, or wider than `ceil(W/2)` or taller than `ceil(H/2)`, decodes at full size; a lossless file ignores `TargetSize` and decodes at full size; PNG ignores `TargetSize`; a request with both `Region` and `TargetSize` throws `ArgumentException` from `JpegCodec` and from `CodecRegistry`.
A5. [test, high] A file cut inside entropy-coded data decodes every row with pixels equal to the reference's decode of the same bytes, and `ImageInfo.Warnings` equals [`jpeg.truncated`]; a file cut inside or before its first SOS header fails with `MalformedFileException`.
A6. [test, high] A file with a corrupted restart marker, garbage bytes before a marker, or flipped bits in its Huffman or arithmetic data, decodes to the reference's pixels with one `jpeg.corrupt-data` warning.
A7. [test, high] `Identify` returns width, height, pixel format, `BitsPerSample` (8, 12 or the lossless precision), the EXIF orientation (tag 0x0112), the ICC profile reassembled from its APP2 chunks, the EXIF, XMP and IPTC blocks, and reads no byte beyond the first SOS segment (a counting `IByteSource`).
A8. [test, neg, high] A declared size over `MaxWidth`, `MaxHeight` or `MaxPixels`, decoded bytes over `MaxDecompressedBytes`, a multi-scan coefficient store over `MaxDecompressedBytes`, metadata over `MaxMetadataBytes`, more scans than `MaxScans`, or scans whose block visits exceed 64 per block of the frame (a file of many one-EOB-run scans) throws `ImageLimitExceededException` before any allocation sized by the offending value (`AllocationHook`).
A9. [test, neg, high] A token cancelled during the marker walk, a sequential scan, a progressive scan or the output pass ends the decode with `OperationCanceledException` before the next segment or MCU row.
A10. [test, high] On every push, every case of `conformance/jpeg-encode` (sizes 1×1 to a photograph; qualities 1, 25, 50, 75, 90, 95, 100; 4:4:4, 4:2:2, 4:2:0 and grayscale; baseline, optimized and progressive; metadata cases) encodes to a file byte-identical to the reference encoder's.
A11. [test, high] Encoding with EXIF, XMP, ICC (including a profile over 65,519 bytes) and IPTC metadata, then decoding the output, returns the XMP, ICC and IPTC blocks byte-identical and the EXIF block byte-identical except the 0x0112 entry, for a block that holds the tag, which equals the frame's orientation.
A12. [test, neg, high] Encode throws `ArgumentException`, writing nothing, for EXIF over 65,527 bytes, XMP over 65,502 bytes, IPTC over 65,506 bytes, an ICC profile over 16,707,345 bytes, a frame outside `EncodeFormats`, or two frames.
A13. [test, high] A progressive encode with `OptimizeHuffman` false produces the same bytes as with it true.
A14. [test, high] Encoding `Rgba8` or `Bgra8` produces the same bytes as encoding `Rgb8` holding the same colour channels.
A15. [test, high] A 4-component file with an Adobe APP14 marker decodes to `Cmyk8` (or `Cmyk16`) with `Inverted` true and the stored values; without APP14, `Inverted` is false.
A16. [test, high] A precision-`p` file above 8 bits decodes to 16-bit samples equal to each value's bit replication to 16 bits, with `BitsPerSample` = `p`; at 8 bits or less, to 8-bit samples replicated to 8 bits.
A17. [test, high] `CodecRegistry.CreateDefault()` decodes and encodes JPEG on Linux, macOS and Windows; on Windows after `UseWindowsImaging()` a JPEG is decoded by `JpegCodec`, not `WicJpegCodec`.
A18. [test, confirmed] The Win32UI suite passes on a `windows=true` dispatch, with tests of WIC itself constructing `WicJpegCodec` directly and the JPEG export goldens of `ExportGoldenTests` re-pinned from the managed encoder's output.
A19. [test, high] One `JpegCodec` instance decoding 8 different corpus files on parallel threads returns the same pixels as decoding them one by one.
A20. [test, high] Fuzz target `jpeg-decode` is registered as asset `fuzz.jpeg-decode` with corpus seeds, and its ledger holds a clean campaign of at least 61 minutes on the epic's final code, and `tools/gates/fuzz_floor.py` prints `fuzz floor: met`.
A21. [test, high] Bench rows `jpeg.decode`, `jpeg.decode.progressive`, `jpeg.decode.scaled8`, `jpeg.encode` and `jpeg.encode.progressive` run in a `bench=true` dispatch against libjpeg-turbo with `compare` `exact`, each side's checksum taken from its timed output and the two equal.
A22. [test, high] `darkraise-aot` runs a `jpeg` module check passing under `--expect v128` and `--expect v128,v256`, and `ModuleGuardTests` passes.
A23. [test, neg, high] The change adds no project (gate 2) and no native import (`CorePortabilityTests`), and the core builds with zero warnings at `latest-recommended`.
A24. [test, high] Every new public type and member is XML-documented with CS1591 an error, and the JPEG section of `src/Darkraise/Imaging/README.md` holds a sample equal to a test's body (gate 8).
A25. [test, high] Every file ported from libjpeg-turbo carries an origin header naming release 3.1.4.1 and the owner's attestation, and `PortedFileHeaderTests` passes.
A26. [test, high] Opening a JPEG whose EXIF says orientation 6 through the engine and exporting it as JPEG on Linux yields upright pixels whose EXIF orientation reads 1; encoding a frame whose `PixelBuffer.Orientation` is 3 with no EXIF through `JpegCodec` writes the 26-byte EXIF block of §5 case 4 with orientation 3.
A27. [test, high] Opening a truncated JPEG through `DocumentManager` succeeds and `OpenResult.Warnings` holds one `RecoveredCorruptData` warning whose text contains `jpeg.truncated`.
A28. [test, neg, high] Exporting a document whose XMP is 200,000 bytes as JPEG succeeds, writes no XMP, and returns an `export.metadata-not-carried` warning naming XMP and its size.
A29. [test, high] Every `MalformedFileException` and `UnsupportedFormatException` the decoder throws names the marker and its byte offset; with two EXIF APP1 segments the first is returned, and IPTC split across two APP13 segments is returned whole.
A30. [test, high] The orientation stamp's four cases of §5 (tag present, absent with orientation 1, absent with orientation 6, no EXIF with orientation 6) produce exactly the bytes §5 states, each checked against bytes written out in the test, and an EXIF block that does not parse is written unchanged.
A31. [test, neg, high] With `DARKRAISE_CONFORMANCE_GATES` unset and `conformance/jpeg-full` not generated, its rows skip with "corpus not generated"; with the variable selecting `nightly`, an absent file fails its row, and a generated file whose SHA-256 differs from the manifest stops the generation step.

## Riskiest assumption

That porting libjpeg-turbo's decoder logic (recovery, block smoothing, component IDCT sizing) onto M1's kernels yields
pixels equal to djpeg's on every row of a corpus that includes real-world quirk files, truncated progressive files and
arithmetic and lossless streams. Gate 3 forbids merging with a `pending` mark, so a row that cannot be matched blocks
the epic. Evidence so far: M1 proved the kernels equal libjpeg-turbo's C code within bound B against recorded vectors
(shared-codec-primitives decisions 10 and 11), never end to end. Unverified — the plan's first task verifies it: it
generates the corpus and references and runs a baseline decoder against the generated and real-world rows before the
other scan types are built.

A second risk, not fatal to the epic: R4's 2x of libjpeg-turbo with its SIMD. The rows are `gated` false here, and
M13's "Performance budget met" judges them.

## Critic findings

Architecture critic, one round (`.dforge/critic-2026-12-01-jpeg-codec-design-report.md`).

- [Blocker] The encoder carried a stale EXIF orientation, so exported photos rotate twice — fixed: §5 Orientation,
  A11 and A26.
- [High] The reference pipeline could not produce the described references — fixed: §6 Reference build (3.1.4.1 from
  source, SIMD off, static link, source list, deterministic generator, `decode` object).
- [High] Oversize metadata failed the whole export as a codec fault; IPTC had no limit or multi-segment rule — fixed:
  §5 limits with IPTC, §3 Segments concatenates APP13, §7 drops an oversize block with a warning, A28.
- [High] `ImageInfo.Warnings` had no consumer — fixed: §7 maps warnings to `ImportWarningKind.RecoveredCorruptData`,
  documents `DecodeToBuffer` dropping them, A27.
- [Medium] Decision 7 misstated how `AddWindowsCodecs` registers WIC JPEG — fixed: Decision 7 restated from the code.
- [Medium] `TargetSize` on lossless files was undefined — fixed: §2.2, A4.
- [Medium] `TargetSize` coordinates were unstated — fixed: stored coordinates, §2.2.
- [Medium] Input buffering and memory were unstated — fixed: §3 Input.
- [Medium] `MaxScans` did not bound work — fixed: §4 scan-work budget, A8.
- [Medium] A18's owner question was open — asked at the spec review.
- [Nit] Changed doc contracts unlisted — fixed: §2.2.
- [Nit] The scaled-size `CheckImage` could never fail — fixed: removed.
- [Nit] Error messages and duplicate segments unspecified — fixed: §3 Segments, A29.

## Review rulings

Fable, spec review round 1 (`.dforge/spec-review-2026-12-01-jpeg-codec-design-1-report.md`): 30 rulings, all applied.

- R1-R5: Decisions 1-5 hold; the critic's Blocker and three Highs are answered (R2-R5 refined by R8-R10).
- R6 [High]: decode corpus split into `conformance/jpeg` (commit) and `conformance/jpeg-full` (nightly); the encode corpus manifest is `encode.json`; `conformance_pending.py` maps `<codec>-<suffix>`; A1 and A10 name their runs.
- R7: Decisions 6, 10, 11, 12 upheld.
- R8-R9: the orientation stamp's four exact cases; the circular oracle claim removed; A30 added.
- R10: APP13 layout stated; IPTC limit 65,506; ICC over 16,707,345 bytes refused.
- R11: Decision 7 upheld; three doc texts corrected; tied to A18.
- R12: `MaxMetadataBytes` defined; definition recorded on M2 register row 12.
- R13-R15: warning codes defined; truncation boundary; entropy-level recoveries through a ported `jdhuff.c` table.
- R16: refusal parity stated; two-component and five-plus files are `refuse` rows.
- R17: A4 rule for small targets; scaled rows only where scales differ; `Extent` doc.
- R18: decoded bytes checked against `MaxDecompressedBytes`.
- R19: scan-work budget a named constant, listed in Out, checked against the corpus.
- R20: fuzz target limits and budgets; five campaigns for gate 4.
- R21: cancellation test seam named in §9.
- R22: `jpeg_gen_optimal_table` ported; three more encoder files.
- R23: A26 reworded to the codec.
- R24: ICC export gap recorded as register row 4.
- R25-R26: corpus bounds, CI timeouts, verify fields, tool checks.
- R27: portable test list completed.
- R28: bench encode rows fit the harness; no change.
- R29: shared API ownership recorded on the M2 register.
- R30: `Finish: keep` recorded; the worktree is asked at the spec review (the `worktree` setting is `ask`).

Fable, spec review round 2 (`.dforge/spec-review-2026-12-01-jpeg-codec-design-2-report.md`): R6 resolved; 9 rulings,
all applied.

- S1: R6 resolved, checked against the cited files.
- S2: `jpeg-full` names tolerance row `conformance/jpeg` and shares `jpeg`'s tool.
- S3: commit rows cropped to 64×64; "every mode once" defined; byte caps enforced by the generator.
- S4: exact `conformance_pending.py` mapping; gates.md and the conformance README updated.
- S5: encode corpus layout and `encode.json` schema; `PamFile` gains 8-bit types.
- S6: `references=jpeg-encode` with its `source.json`; the three `manifest.json` tests in `ci.yml` accept `encode.json`.
- S7: the encode theory carries `Category=Conformance` and follows the gate variable.
- S8: encode corpus bounded at 4 MiB.
- S9: fuzz seeds from `conformance/jpeg/cases`; the fuzz job learns `jpeg-decode`.
