# JPEG 2000 codec

**Asked:** 1. JPEG 2000 decode, JP2 and raw codestreams (R22) 2. JPEG 2000 encode: lossless 5/3, lossy 9/7 with rate or quality layers, tiles, 8 and 16 bit, gray, RGB, alpha (R22) 3. A decoder entry for the PDF filter JPXDecode: a codestream whose colour the caller supplies, palettes and channel definitions, reduced resolution, 1 to 16-bit components of different subsampling 4. HTJ2K decode if its source is BSD-2 (it is) 5. Untrusted input: caps before allocation, cancellation, `FileFormatException` types only (R2) 6. A fuzz target per decoder (R3) 7. At most twice the time of OpenJPEG (R4) 8. The reference's samples on a conformance corpus, bit-exact where lossless; the T.803 classes where the standard gives them (R5) 9. Core, BCL only, NativeAOT clean (R1, R58) 10. Origin headers and notices (R6) 11. XML documentation and a README section with a tested sample (R7) 12. Shared primitives once (R12)
**Panel:** -
**Approved:** -
**Branch:** -
**Closed:** -

## What reading the code found

- Reusable, internal to core: `IsoBmffReader` with `ContainerLimits` for the JP2 boxes, `AllocationHook`, `CodecBuffers.Rent`, `ExifOrientation`, `KnownSignatures`. A codec may reference only `Darkraise.IO`, `Imaging.Pixels`, `Imaging.Codecs` and primitives (`CodecModuleBoundaryTests`).
- `PixelFormat` holds every format needed: gray, RGB, RGBA, BGRA, CMYK (0 is no ink) and Lab at 8 and 16 bits. 1 to 7 and 9 to 15-bit samples are scaled, as TIFF does.
- `Imaging/Pixels`, `DecodeLimits.cs`, `CodecBuffers.cs` and `Codecs/Jpeg` are hashed by many fuzz targets; nothing here edits them. The `serving` target hashes all of `Imaging/Codecs`, so its campaign is void after this epic.
- Every `IImageCodec` type in core is held to the AOT module guards, registered or not, so `Jpeg2000Codec` first appears in part 9, together with its check.
- OpenJPEG's own Release build uses `-ffast-math`: its lossy codestreams then differ between the SSE and the scalar build, and so does a decode of `zoo2.jp2`. Without it both builds gave the same bytes on 61 decodes and 6 encodes.
- `opj_jp2_apply_cdef` loses the opacity type of a channel it has to move (alpha stored first). The managed codec follows the standard; the reference tool takes the order from the command line for that case.
- OpenJPEG 2.5.4 leaves high throughput blocks out when it decodes a tile in part: `ht_dec.c` writes `t1->data`, and the partial path of `t1.c` reads `cblk->decoded_data`. The generator therefore cuts the expected window of such a case from the whole decode, and checks that the 13 windowed MQ decodes equal that cut.
- No free encoder writes high throughput refinement passes: OpenJPH and the pinned nightly files hold cleanup passes only. `jpeg2000_generate.py` (`refined`) adds seeded refinement segments to OpenJPH's streams; OpenJPEG takes them without a message, and OpenJPH's own decoder gives the same samples for the three committed cases.
- A ratio's budget counts everything in the file before the first tile (`opj_j2k_update_rates`), the JP2 boxes included, so a rate-limited JP2 holds other bytes than the same bare codestream.
- `IsoBmffReader` refuses a box that passes the end of the file and a rest of under 8 bytes, both of which OpenJPEG takes; the top level of a JP2 is walked without it.
- The first pixels of a row of tiles can need the coarser component's row above it, one row at most for every sampling, offset and reduction (400,000 random layouts checked).
- The selective bypass starts by a block's bit-planes with its region-of-interest shift (T.800 D.6), in OpenJPEG without it, so the block decoder takes both numbers.
- The T.803 codestreams' notice allows use for conformance testing only, so they are never committed.

**Spike** (tier-1 decoding, one thread, Release JIT, a loaded host; all coefficient hashes equal OpenJPEG's; lane `j2kspike`, `probe/T1.cs`):

| Picture | C# median | OpenJPEG 2.5.4 |
|---|---|---|
| 4000x3000 RGB lossless, 16.6 MB | 1,713 to 1,742 ms | 1,558 to 1,729 ms |
| 2000x2000 photograph, lossless | 456 to 464 ms | 428 to 489 ms |
| The same at 10:1, 9/7 | 145 to 149 ms | 131 to 138 ms |
| The same with selective bypass | 393 to 440 ms | 328 to 394 ms |

With tiering off, which stands in for NativeAOT, the first is 1,824 and the third 152 ms. Tier 1 is about 90% of a lossless and 72% of a lossy decode in OpenJPEG, so R4's factor of two is within reach. Not measured: NativeAOT itself, the wavelets, HTJ2K and the encoder.

## Design decisions

- D1 Source. A port of OpenJPEG 2.5.4 (`https://github.com/uclouvain/openjpeg`, tag `v2.5.4`, commit `6c4a29b0`), BSD 2-Clause; `ht_dec.c` and `t1_ht_luts.h` are BSD 2-Clause too (Aous Naman, Kakadu Software, UNSW). No other source is read. Grok is AGPL and not opened.
- D2 Exactness. Decoded components equal OpenJPEG's built with strict IEEE arithmetic, sample for sample, lossy ones included; an encode equals `opj_compress`'s bytes for the same parameters and the same container (`precedingBytes`). No fused multiply-add, and OpenJPEG's order of operations; SIMD through `Vector128`/`Vector256` with a scalar path of the same result. One risk: `Math.Pow` in the PSNR threshold may differ in the last digit between systems. Where OpenJPEG departs from the standard, the codec follows the standard: the comment at each place names the difference and a test holds it, so none of these is a fault of the port:
  - Encode: a lossless one gets the guard bits its depth and levels can need (`ReversibleGuardBits`), where `opj_compress` writes 2 and loses hard edges between full colours and some pictures of 1 or 2 bits; the byte tests ask for its 2 through `CodestreamParameters.GuardBits`. The forward 9/7 doubles a single sample at an odd place (T.800 F.4.6).
  - Decode: the selective bypass starts by a block's bit-planes with its region-of-interest shift (D.6). A region is told from its background in half units, and a shift over 30 does not clear the background (H.1). High throughput blocks may have a region of interest and placeholder passes (T.814 B.1). A channel's type moves with it (cdef). OpenJPEG's own limits on progression changes (31), layers (its tag trees stop at 999) and passes of a segment beside a region (109) do not hold.
- D3 Layers. JP2 boxes (`Jp2Boxes`), codestream headers (`CodestreamReader`/`Writer`), geometry (`TileLayout`, `PacketSequence`, `TagTree`), block coders, transforms, then `Jpeg2000Decoder` and `Jpeg2000Encoder`, then `SampleMapping`. The codec's public surface is `Jpeg2000Codec`, `Jpeg2000EncoderOptions` and two enums.
- D4 Headers first. Every tile-part header is read before any packet: the tile count and the fewest levels are then known, so `TargetSize` picks the largest halving all tiles have, and a region reads only its tiles. TLM, PLT, PLM, COM, CRG and unknown segments are stepped over unread.
- D5 Region. Tiles outside are skipped; inside a tile, blocks outside the region's windows (widened by the filter's reach) are not decoded, the wavelet runs over the whole tile, and the result is cropped. OpenJPEG's sparse arrays are not ported.
- D6 Grid. The delivered size is the picture's area over the smallest `Dx` and `Dy` of the delivered components (so three components at 2x2 give the half-size picture, as `opj_decompress` does); coarser components are repeated. The decoder keeps the last row of a coarser component for the next row of tiles (`ComponentBandHandler`), and `SampleMapping.GridArea` widens a region to the coarse samples its first column and row need.
- D7 Colour. Gray (fewer than three colours, enumerated 17 or a gray profile), RGB (16, an RGB profile, or unnamed), YCbCr 18 and 24 turned into RGB with OpenJPEG's formulas, CMYK (12 or a CMYK profile), Lab (14, delivered as `Lab16` in the ICC encoding). An unnamed picture whose second or third component is coarser than the first is YCbCr. cdef orders the colours and names alpha; an unlabelled extra component is dropped. An ICC profile goes to `ImageHeader.IccProfile`, never applied. Depth: 8 bits up to precision 8, else 16, scaled `(v * max + half) / inMax`; signed samples are shifted first.
- D8 PDF entry. `Jpeg2000Decoder.DecodeComponents` (internal) returns integer planes with their sampling, depth and sign, the palette applied when asked, the colour boxes reported and not applied.
- D9 Damage. A truncated or damaged codestream gives what was decoded, with the warning `jpeg2000.truncated` or `jpeg2000.damaged`; missing tiles are zero samples. A main header or a JP2 structure that cannot be read, or no tile-part, is a `MalformedFileException`. This is OpenJPEG with strict mode off. The block decoders take 30 bit-planes, a region's shift included, as OpenJPEG's do, which gives the tile up over that. Here a background beside a region loses its lowest planes (T.800 H.3.4), a block over 30 without the shift and a high throughput block of a band over 30 with it are left out, and each gives the warning `jpeg2000.precision-reduced`. All codes stand in `Jpeg2000Warnings`.
- D10 Refused with `UnsupportedFormatException`: Part 2 transforms (MCT, MCC, MCO, CBD), blocks of both coders mixed, a precision over 31 bits, YCbCr components of unequal depth. Blocks over 30 bit-planes are not refused, but lose what D9 says. Of several sets of passes in a high throughput block (the MULTIHT flag of T.814) only the last with a byte is decoded: each holds the whole block, with one more bit-plane than the set before it.
- D11 Caps. `CheckImage` on the size; at most 65,535 tiles and as many tile-parts as their bytes allow; `MaxMetadataBytes` over the marker segments (PPM, PPT, POC, a tile's coding) and boxes that are kept, skipped ones costing nothing as `DecodeLimits` documents; `MaxItems` over top-level boxes; `Jpeg2000Budget` charges planes, packets, blocks (64 bytes) and precincts (96) against `MaxDecompressedBytes` before allocating, one tile at a time. No recursion. Reading stops with the packet bytes, so 65,535 declared layers cost nothing. Two caps came with the review, both an `ImageLimitExceededException`: the resolutions of all components in all tiles, with (R + 16) x n / 128 more for n progression changes over a tile's R resolutions, at most `MaxPixels` / 16 and never under 65,536 (`CodestreamReader`); and the samples of all requested components in the tiles decoded, at most 32 x `MaxPixels` (`Jpeg2000Decoder`).
- D12 Cancellation at each marker, tile and block, every 256 packets, every 64 wavelet lines, every band of rows and every rate trial (`Jpeg2000Checkpoints`).
- D13 One thread and one row of tiles in memory, as every other codec; an untiled picture holds all its planes as 32-bit values.
- D14 Encoder. Output is written front to back and never sought: a bare codestream one tile at a time, a JP2 after its codestream is complete in memory, because the `jp2c` box states its length first. TLM, for the byte tests only and not public, holds every tile the same way. Lossless by default; otherwise ratios or PSNR per layer; one tile, five levels, 64x64 blocks, LRCP. Gray, gray with alpha, RGB, RGBA and BGRA at 8 and 16 bits. JP2 carries the profile or sRGB/gray, cdef for alpha, EXIF and XMP; a bare codestream refuses alpha, a profile or metadata with `ArgumentException` rather than lose it. `CodestreamParameters` holds the rest of `opj_compress`'s switches for the byte tests.
- D15 MQ coder. The JBIG2 epic adds `IO/Compression/MqDecoder`; the coder is the same, but here its registers live in the pass loops' locals, which the spike's speed rests on. Two decoders therefore remain; the review holds this against R12. The state table can be shared if that epic keeps the packed form of `BlockTables.MqStates`.
- D16 Serving. Registering the codec makes JPEG 2000 a serving source and output, so its rows in `ServingDecoderTable` and `ServingEncoderTable` are measured as the TIFF epic did, not left to the guesses for unknown codecs, and `Jpeg2000EncoderOptions` joins `ServeValidation.FirstPartyOptions`.

## Decisions for the owner

- Owner choice: `Jpeg2000EncoderOptions` is lossless by default. Recommended and taken: `opj_compress` does the same, and lossy asks for a ratio a caller should choose.
- Owner choice: a damaged file opens with a warning (D9). Recommended and taken: progressive files are cut on purpose, and PDF viewers show them.
- Owner choice: the T.803 codestreams are fetched by the nightly run and never redistributed. Taken: their notice allows nothing else.
- Owner choice: HTJ2K decodes but does not encode. Taken: OpenJPEG has no HT encoder; OpenJPH (BSD-2) could be ported later.

**Out of scope:** Part 2 extensions, HTJ2K encoding, JPIP, multi-threading, region-of-interest and POC encoding, cinema and IMF profiles, reading JP2 metadata through `MetadataReader`, the PDF filter itself.

## Oracle and corpora

- `python3 tools/conformance/jpeg2000_build.py` builds OpenJPEG 2.5.4 (SHA-256 `a695fbe1…7e27188a`) and OpenJPH 0.33.0 (`3437f296…0cf101f`, BSD 2-Clause) from the pins of `conformance/jpeg2000/source.json` into `~/.cache/darkraise-tools/jpeg2000/<key>/bin`: `opj_compress`, `opj_decompress`, `jpeg2000_reference`, `ojph_compress` and two recording builds (`jpeg2000_vectors.h`).
- `conformance/jpeg2000` (commit gate, LFS for cases and references, 6.8 MB): `python3 tools/conformance/jpeg2000_generate.py --out <dir>` writes 193 rows (181 decode, 12 refused), `components.json` (265 whole, reduced, windowed and stored decodes, a SHA-256 per component, and 66 `deliveries`: reduced decodes as pixels) and `vectors.json` (313 single blocks and wavelet planes: 148 `decode`, 74 `ht-decode` of which 32 with refinement passes, 72 `encode`, 19 wavelet; blocks up to 31x24 samples, 32x32 for the refinement). Two runs gave the same bytes. The C# spike decodes all 148 MQ block vectors to the recorded hashes.
- `conformance/jpeg2000-encode` (commit gate, 0.3 MB): `--encode`; 88 encodes over eight pictures, three of them rate-limited JP2 files, with the SHA-256 of `opj_compress`'s output.
- `conformance/jpeg2000-t803` (nightly, generated): `--t803 <cases> --baseline <references> --htj2k <files>`; 61 files pinned one by one in `source.json`. OpenJPEG meets the T.803 class 1 limits on all 52 components of the 23 profile 0 and 1 files, so equality with it does too.

## Parts

Every part: the session's rules; ported files carry the five-line origin header `PortedFileHeaderTests` checks (see `BlockTables.cs`); C# contracts in `src/Darkraise/Imaging/Codecs/Jpeg2000` (below `<J>`), tests in `tests/Darkraise.Tests/Imaging/Codecs/Jpeg2000` (`<T>`) through `Jpeg2000Assets`. A part replaces the throwing bodies of the files it owns and keeps their signatures; `CodestreamModel.cs`, `Jp2Model.cs`, `Jpeg2000Budget.cs`, `Jpeg2000Checkpoints.cs`, `Jpeg2000Warnings.cs`, `Jpeg2000EncoderOptions.cs`, `BlockTables.cs` and `Jpeg2000Assets.cs` change only through the main session. Line numbers are of OpenJPEG 2.5.4's `src/lib/openjp2`. Sizes include tests.

### Step 1 (six parts side by side)

1. **Block decoder** (1,000 lines). Owns `<J>/BlockDecoder.cs`, `<J>/MqDecoder.cs`, `<T>/BlockDecoderTests.cs`. Ports `mqc.c` 420 to 490, `mqc_inl.h`, `t1.c` 254 to 305, 353 to 1412, 1451 to 1548 (the flags' borders) and 1998 to 2182, the decoding functions; starts from the spike's `T1.cs`. Tested alone: the 148 `decode` vectors; damaged data and empty segments never read outside the span. Reports: Release times beside the table above; `spike.c dump` in the session's scratch folder writes the block dumps again.
2. **High throughput decoder** (2,300). Owns `<J>/HighThroughputBlockDecoder.cs`, `<J>/HighThroughput*.cs` (new), `<T>/HighThroughputBlockDecoderTests.cs`. Ports `ht_dec.c` 1 to 2689 and `t1_ht_luts.h`. Tested alone: the 74 `ht-decode` vectors, 42 with a cleanup pass alone and 32 with one or two refinement passes (12 of them vertically causal), wrong lengths refused. Reports: ns per sample.
3. **Transforms** (1,800). Owns `<J>/Wavelet*.cs`, `<J>/ComponentTransform.cs`, `<T>/WaveletTests.cs`, `<T>/ComponentTransformTests.cs`. Ports `dwt.c` 200 to 1160 and 1170 to 2203 (whole-tile paths), 2277 to 2440, 3077 to 3732 (not 2441 to 3070 or 3735 to 3965, the partial ones), `mct.c` 60 to 464 without the custom transforms, `tcd.c` 2265 to 2360 and 2469 to 2510. Tested alone: the 19 wavelet vectors, each at every vector width with `DOTNET_EnableAVX2=0` and `DOTNET_EnableHWIntrinsic=0`; literals for the colour transforms, clamps and steps. Reports: times at 4000x3000 beside `opj_decompress`.
4. **Codestream and geometry** (2,600). Owns `<J>/CodestreamReader.cs`, `<J>/CodestreamWriter.cs`, `<J>/TileLayout.cs`, `<J>/PacketSequence.cs`, `<J>/TagTree.cs`, `<T>/Codestream*Tests.cs`, `<T>/TileLayoutTests.cs`, `<T>/PacketSequenceTests.cs`, `<T>/TagTreeTests.cs`. Ports `j2k.c` 1927 to 5310 (readers and writers of SIZ, COM, COD, COC, QCD, QCC, POC, PPM, PPT, TLM, PLT, SOT, SOD, EOC, RGN; POC, PPM, PPT and RGN only read, TLM and PLT only written), 8892 to 9160, 9699 to 10110, 10789 to 11425, the writing order of 13073 to 13160; `tcd.c` 760 to 1280; `pi.c` 221 to 1013, 1215 to 1585 and 2131 to 2160; `tgt.c`; `bio.c`. Tested alone: every corpus header against `components.json`, the refused rows by exception, a written header against the first bytes of the `opj_compress` files, packet orders against a plain sort of all positions, tag trees round trip.
5. **JP2 and pixels** (1,800). Owns `<J>/Jp2Boxes.cs`, `<J>/SampleMapping.cs`, `<J>/Sample*.cs` (new), `<T>/Jp2BoxesTests.cs`, `<T>/SampleMappingTests.cs`. Ports `jp2.c` 473 to 536, 561 to 1870, 1904 to 2100 (what the writer chooses), 2262 to 2426 (the walk), 2537 to 2830, and `src/bin/common/color.c` 60 to 480 and 1100 to 1175; the mapping is specified by `deliver` in `tools/conformance/jpeg2000_reference.c`. Tested alone: the boxes of the `jp2-*` cases against literals (`jp2-truncated-50` and `jp2-trailing-bytes` hold the walk), mapping of small planes against values read from the references, writer output read back and compared with `opj_compress`'s JP2 bytes.
6. **Block encoder** (1,100). Owns `<J>/BlockEncoder.cs`, `<J>/MqEncoder.cs`, `<T>/BlockEncoderTests.cs`. Ports `mqc.c` 179 to 419 and 478 to 523, `t1.c` 306 to 411, 479 to 581, 743 to 924, 1051 to 1262, 1416 to 1548, 2206 to 2450 and 2522 to 2741, the encoding functions, with 254 to 305 as part 1 has them. Tested alone: the 72 `encode` vectors: bytes, passes and distortions exactly. Reports: times on the photograph beside `opj_compress`.

### Step 2 (after step 1, two side by side)

7. **Decoder** (1,900). Owns `<J>/Jpeg2000Decoder.cs`, `<J>/PacketReader.cs`, `<J>/TileDecoder.cs`, `<T>/Jpeg2000DecoderTests.cs`, `<T>/Jpeg2000DamageTests.cs`. Ports `t2.c` 175 to 218 (the readers), 393 to 598, 620 to 660, 1050 to 1705, `tcd.c` 1545 to 1800, 2009 to 2260 and 2778 to 2870 (the blocks a window needs), `t1.c` 1610 to 1990 (ROI, dequantisation), `j2k.c` 10111 to 10210 and 11949 to 12147, `jp2.c` 1036 to 1150 (palette). Uses parts 1 to 5. Tested alone: every entry of `components.json`, `ht-refined-*` with 2 and 3 passes a block among them; damage; memory held against the budget. Reports: whole decodes beside `opj_decompress`.
8. **Encoder** (2,000). Owns `<J>/Jpeg2000Encoder.cs`, `<J>/PacketWriter.cs`, `<J>/RateAllocator.cs`, `<J>/TileEncoder.cs`, `<T>/Jpeg2000EncoderTests.cs`. Ports `t2.c` 167 to 384 and 662 to 1005, `tcd.c` 233 to 710, 1449 to 1540, 2438 to 2690 and 2907 to 2930, `t1.c` 2452 to 2513, `pi.c` 1587 to 2065 (tile-parts), `j2k.c` 1749 to 1885 (how many), 5309 to 5495, 7679 to 8390 and 12820 to 13440; tile-parts only where no position stands before the split in the progression, others are an `ArgumentException`. Uses parts 3, 4 and 6. Tested alone: all `j2k` cases of `encode.json` byte for byte; the `jp2` ones with part 5's writer, whose length is their `precedingBytes`.

### Step 3

9. **Codec and integration** (1,800). Owns `<J>/Jpeg2000Codec.cs`, `<T>/Jpeg2000CodecTests.cs`, `<T>/Jpeg2000EncodeTests.cs`, `<T>/Jpeg2000CorpusTests.cs`, `<T>/Jpeg2000LimitsTests.cs`, `<T>/ReadmeJpeg2000Tests.cs`, `<T>/Jpeg2000NoticesTests.cs`, `tests/Darkraise.Imaging.Testing/Fuzzing/Jpeg2000DecodeTarget.cs`, `tools/tests/test_jpeg2000_generate.py`, and, as the main session, every shared file.
   - Codec: id `jpeg2000`, `image/jp2`, extensions `.jp2`, `.j2k`, `.j2c`, `.jpc`, `.jph`, `.jhc`; one frame; `TargetSize`, region and full decode; EXIF orientation as `TiffCodec` treats it.
   - Shared files: `CodecRegistry.cs`, `KnownSignatures.cs`, `THIRD-PARTY-NOTICES.md` (OpenJPEG, and OpenJPH if its files count as redistributed output), `register.json` (`conformance.jpeg2000`, `-encode`, `-t803`, `fuzz.jpeg2000-decode`), `tolerances.json` (`conformance/jpeg2000`, 0), `generate.py` (three formats over `jpeg2000_generate.py`; `-t803` fetches the entries of kind `case` and `baseline`), `.gitattributes` (`jpeg2000-encode/sources/**`), `.github/workflows/ci.yml` (fuzz seeds), `src/Darkraise/Imaging/README.md`, `conformance/README.md`, `CLAUDE.md`, `tests/Darkraise.AotTests` (a lossless, a lossy and an HT decode, one encode), `rows.json` (lossless and 10:1 decode, lossless encode, against the OpenJPEG above).
   - Serving (D16): `ServeValidation.cs`, `ServingDecoderTable.cs`, `ServingEncoderTable.cs`, `serving-memory.json`, `MemoryProbeTests.cs`, `EncoderTableTests.cs`; decode rows over an untiled and a tiled file, encode rows lossless and lossy.
   - `tools/tests/test_workflows.py`, which pins the fuzz seed and LFS lines of `ci.yml`.
   - Closed lists: `CodecChecks.Codecs`, `ModuleGuardTests`, `SimdGuardTests`, `CheckRegistryTests` and the AOT matrix's acceptance copy, `PngDecodeTargetTests.Ids`, `fuzz-harness.acceptance.cs`, `PortedFileHeaderTests`, both `CodecArchitectureAcceptanceTests`, `shared-codec-primitives.acceptance.cs`, `CodecRegistryResolutionTests`, `AssetClassificationTests`.
   - Removes every `pending` mark in the same commit. Until then the rows name `2026-11-24-m4-pdf-read-render.md#2`.

## Acceptance

- A1 (asked 1, 4, 8): all 193 rows of `conformance/jpeg2000` pass with tolerance 0 — `ConformanceTests` rows `jpeg2000/*`.
- A2 (asked 1, 3, 8): all 265 decodes of `components.json` (whole, reduced, windowed, stored components) have its hashes — `Jpeg2000DecoderTests`; the 66 `deliveries` come back for a `TargetSize` of their size, and a region equals the same cut of the whole picture — `Jpeg2000CodecTests`.
- A3 (asked 8): the 61 rows of `jpeg2000-t803` pass — gate 6; `--t803 … --baseline …` prints `0 outside`.
- A4 (asked 2): all 88 cases of `encode.json` give `opj_compress`'s SHA-256 — `Jpeg2000EncoderTests`; every encode format reads back exactly when lossless, and `opj_decompress` agrees — `Jpeg2000EncodeTests`.
- A5 (asked 3): `DecodeComponents` returns a palette picture both ways, a subsampled 10-bit one and a reduced one without applying colour — `Jpeg2000DecoderTests`.
- A6 (asked 5): each cap of D11 is hit by a file that would pass it otherwise, each checkpoint of D12 cancels, damaged files throw only the three types — `Jpeg2000LimitsTests`, `Jpeg2000DamageTests`.
- A7 (asked 6): `jpeg2000-decode` is registered, replays, and has a clean 61-minute campaign — gate 4.
- A8 (asked 7): the three benchmark rows are at most twice OpenJPEG's time — a `bench=true bench_rows=jpeg2000.*` dispatch.
- A9 (asked 9): `darkraise-aot` passes its JPEG 2000 checks at both vector widths — gate 5.
- A10 (asked 10): `PortedFileHeaderTests` and `Jpeg2000NoticesTests` pass.
- A11 (asked 11): no CS1591, and `ReadmeJpeg2000Tests` holds the sample — gate 8.
- A12 (asked 12): `shared-codec-primitives.acceptance.cs` passes with D15's reason recorded there.

- A13 (asked 9, D16): the serving rows hold — `MemoryProbeTests` and `EncoderTableTests` in Release.

## Gates

- 1, 2, 3 and 12 at the end; 4, 6 and 14 through the nightly sweep; 5, 13, 15 and 16 on the push run; 7 and 8 in the review; 11 as the merge requires; 17 because the sweep gains a format. Not called for: 9 (no data change), 10 (a milestone close), 18 (nothing drawn changes).
- Focused checks while building: the lane's `FullyQualifiedName~Jpeg2000`; `tools/warnings.sh core src/Darkraise/Imaging/Codecs/Jpeg2000` adds none.

## Log

- 2026-12-23: tools, three corpora, contracts, step vectors and the spike written. Contracts compile with warnings as errors in the lane `jpeg2000`; nothing in the repository's own projects was built or run.
- 2026-12-23: a critic's ten findings, each checked against the source or the tools; all accepted. The window of `ht-tiles` had been recorded from OpenJPEG's faulty partial decode; refinement passes, odd tile rows of subsampled pictures, rate-limited JP2 files and a cut JP2 had no case. Changed: `CodestreamWriter`, `Jpeg2000Encoder.Encode`, the comments of `CodestreamReader`, `Jp2Boxes`, `ComponentBandHandler`, `SampleMapping.GridArea` and `HighThroughputBlockDecoder`, the generator, both commit corpora, the origin ranges. The band's extra row is one, not the ratio of the samplings the critic named.
- 2026-12-23: found on the way: the first block vectors held at most 48 samples, mostly 2x2 and 3x2, too few for one stripe of four rows; the generator now takes the largest block of each kind as well.
- 2026-12-23: found while writing the briefs: OpenJPEG's irreversible steps hold the band's gain in an encode and not in a decode, so `TileLayout.Create` gained `encoding`; contracts compiled again.
