# Verify review: the judge's rulings (dforge:judge-opus)

Over `verify-review-1.md` to `verify-review-6.md` and G1 of `verify-gates.md`, on `d7f2ff3`. The judge edited, built and ran nothing.

## Rulings

| Id | Ruling | Severity | Reason and evidence |
|---|---|---|---|
| R1-F1 | Confirmed | Low | plan.md:163 names `TiffMalformedTests` and `TiffCancellationTests`. Neither is in `tests/Darkraise.Tests/Imaging/Codecs/Tiff/`, and no Log line records the change. Same issue as R4-F2. |
| R1-F2 | Confirmed | Low | CodecRegistry.cs:443 filters on `ParamName: "region" or "request" or "header"`. The only wrapping test, `CodecRegistryFrameTests.NullFrameCount_PassesThrough`, throws with `frame` and no region, so no test sets `regionChecked` with another name. |
| R1-F3 | Confirmed | Low | README:992 leaves out compression 32771 and photometric 4, which TiffPage.cs:541 and :559 refuse. It also omits CMYK above 16 bits (Log line 194). TiffCodec.cs:15 lists fewer still. |
| R2-F1 | Confirmed | Medium | The `CopySegment` loop (TiffJpegStream.cs:185) stops at `FF FF`, and line 202 then copies the rest as stored, APPn included. With JFIF present, `JpegColorSpaceRules.Resolve` returns YCbCr before it looks at the inserted APP14. libtiff sets `JCS_UNKNOWN` (tif_jpeg.c:1398). The result is silently wrong colours for RGB pages, and YCCK instead of CMYK. |
| R4-F1 | Confirmed | Medium | The cap at TiffSegments.cs:229-235 ("a JPEG strip or tile is limited to") is matched by no test. A7 asks for every D14 cap to be hit. |
| R4-F2 | Confirmed | Low | `A_file_cut_anywhere_…` (TiffLimitsTests.cs:159) only calls `Identify`. For `Decode`, the three-exception rule is held only by the `tiff-decode` target's `Expected` predicate and `Cases_fail_only_as_expected`. |
| R4-F3 | Confirmed | Low | `tiff.metadata-ignored` is added at TiffCodec.cs:336. No test reads it, and the manifests list only the fax, JPEG and directory warnings. |
| R4-F4 | Confirmed | Low | `Write` stores big-endian values, so an 8-byte field holding a count-1 LONG has its value in the last 4 bytes and reads as 0. The only big-endian BigTIFF caller (`Both_byte_orders…(false, true)`) only identifies. |
| R4-F5 | Confirmed | Low | TiffIdentifyTests.cs:54 falls back to "BitsPerSample". Today the only row that uses it is `refuse-bits-per-channel`. |
| R4-F6 | Confirmed | Low | The floor's `Decoded` list holds `d3-ycbcr` alone, and the pair test combines only compression, segments and planes. |
| R4-F7 | Confirmed | Low | TiffCorpusFloorTests.cs:136-137 loads `conformance/tiff/manifest.json` only, so `tiff-full` rows are not checked for `pixelFormat`. |
| R5-F1 | Confirmed | Medium | `merge` minimises into a fresh `corpus/` with hash names (run.py:401-404). `take` then replaces the store's corpus when it is at most 8 MiB (run.py:669-674). The tests pin corpus files by case id (TiffDecodeTargetTests.cs:123/126, CcittFaxTargetTests.cs:80). Following the plan's final step (plan.md:181) makes the last commit's push run fail. |
| R5-F2 | Refuted | n/a | `tiff-encode/encode.json` has 62 rows covering all ten formats (Rgb8 18, Rgba8 8, Rgba16 8, and 4 each for the other seven). If a format left `EncodeFormats`, `Tiff_encodes_to_its_recorded_hash` would fail, so A5's ten formats are enforced. |
| R5-F3 | Confirmed | Low | The comment at CcittFaxTargetTests.cs:83 promises "decodes without damage", but the loop only checks `Pass` and `ExceptionType` is null. |
| R5-F4 | Confirmed | Low | `Worst_seed_is_stopped…` runs under the 60 s `TheoryDeadline`. The only Timing test is `Peak_input_runs_within_the_bound`. |
| R6-F1 | Confirmed | Low | tiff_reference.c:475 computes `down` as `(h + rps - 1) / rps` with `rps` = 2^32-1, which wraps to 0. Line 479 then divides by `per_plane` = 0. libtiff only chops contiguous pages, so a planar page keeps that value. |
| R6-F2 | Confirmed | Low | The IFD loop is only a warning (tif_dirread.c:5716) and returns 0 at :4269, so `last_error` stays empty and the tool prints `chain`. The diags before the `break` (tiff_reference.c:855-857) are never printed. |
| R6-F3 | Confirmed | Low | The manifest has no JPEG row in `fill-order-2` or `layout-single-strip`. `TiffLimitsTests` does decode a single-strip JPEG page (`AddProgressiveJpegPage`), but nothing tests the no-allowance rule or a FillOrder 2 JPEG page. |
| R6-F4 | Confirmed | Low | `TIFFReadRGBAImageOriented(..., 0)` at tiff_reference.c:878 has stop-on-error off. A failed strip read ends the image only when `stoponerr` is set (tif_getimage.c:1229). |
| R6-F5 | Confirmed | Low | generate.py:528 passes tiff-encode's own `source.json`, which holds no library pins, to `build_libtiff`, which raises (generate.py:4014-4015). Line 2658 uses `reference_pin`; this line does not. |
| R6-F6 | Confirmed | Low | The cache key (generate.py:4017-4020) holds the configure options, the zlib sources, the pins and the tool source. It leaves out the cmake `-D` flags, `-O2` and the version define. |
| R6-F7 | Refuted | n/a | The README (line 104, not 122) says `generate.py tiff --build-only`, which works and builds the same `tiff_reference` the encode check needs, because tiff-encode's `referencePin` is `tiff`. The broken command is in the test file's comment, which R6-F5 covers. |
| G1 | Confirmed | Medium | 2 × (131,072 + 1) × 4 = 1,048,584 bytes, over the 1,048,576 budget. The decoder (CcittFaxDecoder.cs:79-83) sizes its arrays as libtiff's `Fax3SetupState` (tif_fax3.c:639-652: `nruns` doubled for 2D, `2*nruns` allocated) plus one entry each. The root cause is therefore the target's budget and its wrong remark ("two of 65,569 entries", CcittFaxTarget.cs:22). The decoder is not at fault. |

## Fix notes (Medium)

- R2-F1: `CopySegment` must skip fill `FF` bytes and stray bytes between markers, as `NextMarker` does, and keep removing APPn until SOS. A test needs a segment `FF D8 FF FF E0 …JFIF…` in an RGB page, plus a CMYK page with an APP14 transform 2 after a fill byte. Each must decode to its stored samples; both would fail today.
- R4-F1: Add a `TiffLimitsTests` case with a JPEG strip or tile whose width × SegmentHeight exceeds max(`MaxPixels`, 2^20). It is accepted under the page and frame checks, and it must throw `ImageLimitExceededException` naming "a JPEG strip or tile is limited to". Without lines 229-235 it would decode instead.
- R5-F1: Pin the stable `seeds/` folder to the cases instead of `corpus/`, and only check that every corpus unit passes. Otherwise `take` has to keep the store's corpus for these targets. Running the two tests on a store whose corpus holds hash-named units must fail today and pass after.
- G1: Raise `IdentifyBudget` and `BufferBudget` to hold the widest 2D line's two arrays (at least 1,048,584 bytes plus whatever else the target allocates), and correct the remark. Commit the input as `fuzz/ccitt-fax/repros/overcap-d13505878f11` so `FuzzReplayTests` replays it. That replay, and a `CcittFaxTargetTests` case for Group 4 and Group 3 2D at width 65,535, fail today.

## Gate 7 (untrusted-input contract)

TIFF decoder: pass.
- Frames and directory chain: checked against `MaxFrames` at TiffChain.cs:73, with `MaxChainLength` at :41.
- Entries: `MaxEntries` = 4,096 is passed to `ContainerLimits` (TiffChain.cs:15, 44), so `TiffReader` checks it before reading a table. The running total of entry bytes is checked against `MaxMetadataBytes` at :81.
- Samples per pixel: at most 16, TiffPage.cs:131.
- Dimensions and pixel count: TiffPage.cs:376-380 (`CheckImage`). Tile sides are capped at :393.
- Decompressed size: `Charge` (TiffSegments.cs:369-378, in 128-bit arithmetic) runs before the offset and count arrays are allocated (:121-123). The running totals are checked at :20, :44 (`MaxDecompressedBytes`) and :55 (`MaxInputBytes`). A segment's bytes are charged at :192 before they are read. The JPEG pixel cap is at :229 and the array cap at :238.
- Metadata: `MaxMetadataBytes` at TiffMetadataReader.cs:335.
- Cancellation: directories at TiffChain.cs:61 and TiffCodec.cs:267; bands at TiffCodec.cs:511 and :565; tiles at :555; fax lines at TiffSegments.cs:804; the metadata walk at TiffMetadataReader.cs:288.
- Exception types: the `tiff-decode` target accepts only `MalformedFileException`, `UnsupportedFormatException` and `ImageLimitExceededException` (TiffDecodeTarget.cs, the `Expected` predicate). It replays every commit case (`Cases_fail_only_as_expected`), and the local 1-minute campaign was clean. `Identify` is also covered by `A_file_cut_anywhere_…`.
- Fuzz targets: `fuzz.tiff-decode` (register.json:1424) and `serving` through its seed `fuzz/serving/seeds/tiff.tif`.

CCITT decoder: fail until G1 is fixed.
- Its only allocation is the run arrays, which are linear in width (CcittFaxDecoder.cs:79-83, checked against `Array.MaxLength`). The width comes from the caller: the TIFF codec's segment width, capped by the image and tile-side limits.
- Its line loop is cancelled by its caller once per line (TiffSegments.cs:804).
- Damage never throws (only `ArgumentOutOfRangeException` for misuse, lines 74-80 and 115), and the target fails a run on any exception.
- The target is registered (`fuzz.ccitt-fax`, register.json:1436), but its campaign fails with G1. Gate 7 requires a fuzz target that gate 4 covered.

## Gate 8 (documentation): pass

- The only new public type is `TiffCodec`, in `src/Darkraise/Imaging/Codecs/Tiff/`. `src/Darkraise/Imaging/Codecs/.editorconfig` sets `dotnet_diagnostic.CS1591.severity = error`.
- The new CCITT types are all internal (CcittFaxDecoder.cs:10-53, CcittFaxTables.cs:10-34), and `src/Darkraise/IO/.editorconfig` also sets CS1591 to error. `warnings.sh` reported 0 warnings for both folders.
- README `## TIFF` is at src/Darkraise/Imaging/README.md:969. `ReadmeTiffTests.Decoding_and_encoding_sample` calls `AssertTheReadmeShows("## TIFF", "tiff", …)`, which compares the README's first `csharp` block with the lines between `// README:tiff` and `// README:end` (ReadmeResamplingColourTests.cs:123-139). It passed in Verify's run.

Confirmed findings: 0 Blocker, 0 High, 4 Medium, 17 Low (2 refuted).
