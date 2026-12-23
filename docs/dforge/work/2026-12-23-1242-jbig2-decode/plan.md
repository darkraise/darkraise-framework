# JBIG2 decoder

**Asked:** 1. JBIG2 decode (R23; CCITT exists since the TIFF epic): the full decoder for PDF streams (embedded organisation, globals segment) and standalone `.jb2` files (sequential and random access) 2. Generic regions with every template, typical prediction and MMR; refinement regions; symbol dictionaries; text regions; pattern dictionaries; halftone regions 3. Huffman with every standard table and custom tables; arithmetic integer decoding 4. Page information, striped pages, combination operators, end of stripe and extension segments 5. Decode only 6. Untrusted input is capped, cancellable and fails with the three known exceptions (R2) 7. A fuzz target with a clean campaign (R3) 8. At most twice the reference's time (R4) 9. Conformance corpora with an independent reference (R5, R9) 10. Origins and notices (R6) 11. Public documentation and a tested sample (R7) 12. NativeAOT.
**Panel:** -
**Approved:** -
**Branch:** -
**Closed:** -

## What reading the code found

- `IO/Compression/CcittFaxDecoder` (libtiff's, internal) decodes T.6 lines packed with 1 black, which is JBIG2's own row format. It does not say how many bytes it consumed, which the bit planes of an MMR halftone need, and it has neither PDF's `EncodedByteAlign` nor a mark that a line was the end of the block.
- Warm, that decoder is as fast as libtiff: 4.0 to 4.8 ms against 6.1 ms (libtiff 4.7.1, `TIFFReadEncodedStrip`) on a 4959x7017 Group 4 page, 2.5 against 3.1 ms on 042_3. `TiffCodec` takes 140 to 230 ms for the same page (best 138.5 of 60 runs), so the TIFF epic's 23.6 times lies in the codec's one-bit sample conversion (`TiffSampleRows`), not in the fax decoder. A decoder on change positions with a 64-bit bit buffer took 20 and 41 percent off two pages (lane `jbig2fax`): not worth a second path.
- No `PixelFormat` holds one bit a pixel. PNM and TIFF deliver bilevel images as `Gray8` with `ImageInfo.BitsPerSample` 1.
- The PDF module (M4) will live in the same assembly, so it can call an internal entry point.
- `DecodeLimits.MaxItems` (10,000) is a container cap: SerenityOS's `manysyms` files hold 262,144 symbols in one dictionary, so symbols are bounded by the work budget (D6), not by it.
- Three decoders were run on every candidate file. PDFium 161.0.8216.0 gives the known source bitmap on all 118 SerenityOS files, on 640 halftone variants whose expected page was computed from T.88's own equations, and on 1,136 refinement bitmaps of 1 to 71 pixels width. jbig2dec 0.20 gets nearly every refinement bitmap wrong and some AND, XNOR and halftone pages; poppler 25.03 gets refinement with typical prediction and halftone skipping wrong.
- PDFium has one defect of its own, which no public file shows: `trd_proc.cpp` 175 and 177 (`DecodeHuffman`) take a quarter of a refined symbol's growth where T.88's Table 12 and its own `DecodeArith` (347, 349) take the half. Growths of -2 to 1 hide it. poppler and the source bitmaps agree on all of them.
- Its symbol dictionary decoder has two loops data can keep turning without output: height classes without a symbol, and export runs of length 0. A dictionary of 31 or 28 bytes ran past an 8 s timeout. It caps references at 64 a segment, which T.88 does not, and rebuilds the symbol list for every aggregate symbol.
- `042_13.jb2` and `042_14.jb2` of the UBC suite decode in none of the three, and Apache PDFBox leaves them out too.

**Spike** (Release, JIT, a loaded host, medians of early runs, so the C# column is an upper bound; every output's SHA-256 equals the source bitmap's; lane `jbig2`, `probe/GenericSpike.cs`):

| Page | C# | jbig2dec 0.20 | PDFium |
|---|---|---|---|
| Generic template 0, 4959x7017 | 24.7 ms | 125 ms | 74 ms |
| The same with typical prediction | 19.4 ms | 51 to 63 ms | not measured |
| 042_1, 1728x2339, template 0 | 7.7 ms | 14.2 ms | not measured |
| 042_5, template 2, moved adaptive pixel | 18.5 ms | 24 to 31 ms | not measured |
| 042_7, template 0, four moved adaptive pixels | 27.5 ms | 41 to 48 ms | 57 ms |
| 042_3, MMR, through `CcittFaxDecoder` | 2.5 ms warm (8.9 to 9.7 ms in the first runs) | 4.5 ms | 7.75 ms |

Symbol, text, refinement and halftone decoding were not measured. Reference times: 503 ms for the 15 pages of `20123110003.jb2` (jbig2dec), 20 ms for the refinement page 042_21 (PDFium).

## Design decisions

- **D1 Origin.** The decoding procedures (6.2 to 6.7), the arithmetic coder, the integer decoders, the Huffman tables and the composition are ported from PDFium `core/fxcodec/jbig2` at `5f9b5daac01fad24c0d6604d120922ce10a7b910` (BSD-3-Clause, "Copyright 2014 The PDFium Authors"), the commit the oracle wheel was built from. A difference is a port error unless T.88 and a source bitmap say otherwise. Known and not ported: the quarter in `DecodeHuffman` of `trd_proc.cpp` (use the half, `value >> 1`, in one place for both coders); the endless loops (D6); the null symbols (an empty symbol is a bitmap of width or height 0, and an instance of it counts and moves S like any other, 6.4.5); an out-of-band value read as 0 where none may stand (malformed). The segment layer, page assembly, limits and codec are our own work from T.88, because PDFium's are written around its document object and repair damage silently. PDF.js is not used: its current decoder is PDFium compiled to WebAssembly. jbig2dec is AGPL: run as a program, never read for code, copied or linked.
- **D2 Home.** `src/Darkraise/Imaging/Codecs/Jbig2`: a public `Jbig2Codec : IImageCodec` for files and the internal `Jbig2Document.OpenEmbedded` for PDF.
- **D3 Codec.** Id `jbig2`, `image/jbig2`, `.jb2` and `.jbig2`, signature `97 4A 42 32 0D 0A 1A 0A`; `Decode` and `MultiFrameDecode`; a page is a frame with its own size, as in TIFF. Pages are `Gray8`, black 0 and white 255, `BitsPerSample` 1. Resolution comes from page information. In the default registry.
- **D4 PDF.** `Jbig2Document.OpenEmbedded(globals, page)` returns a one-page document whose `Decode` gives packed rows, 1 black; the PDF filter inverts them. A page without end of page or end of file segments is whole.
- **D5 Contract between the parts.** `Jbig2Parameters.cs` holds the segment headers as records; `Jbig2Procedures` decodes one segment's data into a new `Jbig2Bitmap`. The segment layer checks every header value's range before it builds a record; the procedures check what only coded data shows.
- **D6 Limits (R2).** One `Jbig2Work` a page. `DecodeLimits.CheckImage` passes the page, every region, symbol, collective bitmap, pattern row and gray plane before its allocation. `MaxDecompressedBytes` is a work budget: a decoded bitmap costs 256 plus its pixels; a symbol instance or halftone cell 64 plus the bytes it covers; a segment, table line, declared symbol and declared pattern 64; a height class and an export run 1,024 (`ClassUnits`), which alone ends the two loops data can turn without output; a set of arithmetic contexts its length, retained ones included. Every symbol a segment receives through its references costs 64, charged by the segment layer on the sum of the dictionaries' counts, repeats included, before the list is built; there is no cap on the number of references. The charge comes before the work and before any array sized by a declared count. Pages are capped by `MaxFrames`. The budget is per page, so a 100-page document at 600 dpi decodes at the defaults; what is kept between pages is bounded by D12.
- **D7 Damage.** A segment whose header or data passes the file's end, a reference to a missing, later or wrong segment, and a bad header value fail the page with `MalformedFileException`; no partial page is delivered. Arithmetic data that ends early reads as after a marker (E.3.4), bounded to its segment, which PDFium's reader is not. Huffman and MMR data that ends early is malformed.
- **D8 Tolerated**, because files in the corpora or PDFium need it: an end of file segment with a page association; retention flags that say a used segment is not kept (jbig2enc); refinement table bits without refinement; `SDRTEMPLATE` without `SDREFAGG`; a gray value past the last pattern, drawn as the last; missing end of page and end of file; an unknown page count; a dictionary that exports fewer symbols than it declares; two segments of one number, of which references mean the first, the globals before the page (PDFium's order).
- **D9 Unsupported** (`UnsupportedFormatException`): the twelve-pixel template and the colour extension of T.88's amendments, which no available decoder implements and so no reference checks; reserved segment types; an unknown extension marked necessary. Comments, profiles and other unknown extensions are skipped.
- **D10 Stripes and unknown lengths.** The whole file is in memory, so a page of unknown height takes its height from its last end of stripe, or without one from its lowest region, when the document is opened. An immediate generic region of unknown length (7.2.7) ends at `00 00` (MMR) or `FF AC`, followed by its row count.
- **D11 Arithmetic coder.** `Jbig2ArithmeticDecoder.cs` in the codec's folder, owned by Part 1: a byte a context (index twice plus the MPS) over a packed `uint` table, as the spike has it. JPEG 2000 has the same coder, but its contracts port OpenJPEG's inlined into its block decoder; the two share nothing, and neither epic writes `IO/Compression/MqDecoder.cs`.
- **D12 Threading and kept dictionaries.** One page on one thread. A document is not thread safe; the procedures hold no state. A dictionary or table that belongs to no page is decoded once and kept with the units its own decode cost (`Jbig2Work.Spent` before and after); every page that uses it is charged them again, once, so a page's outcome does not depend on the pages decoded before it. What is kept cost `MaxDecompressedBytes` in all at most, which bounds its memory too, a unit being at least the bit it stands for and 64 units a list entry. One past that is dropped with its page and decoded again for the next.
- **D13 Reference.** PDFium's bitmap must equal the source bitmap where a file has one, and another witness must agree with it: every row of `cases.json` names its witnesses. The rows PDFium gets wrong (D1) are named by the generator, which checks that PDFium still differs and that poppler gives the source bitmap. The tolerance is 0.
- **D14 R4's reference is PDFium**, the origin, timed through `FPDFImageObj_GetBitmap`. jbig2dec is not linked into a benchmark tool because of its licence; its times stand above.
- **D15 CCITT for PDF (R23).** `CcittFaxDecoder` gets what a PDF filter cannot do from outside: `CcittFaxOptions.ByteAligned` (every line begins on a byte boundary, `EncodedByteAlign`), `EndOfBlock` (the last line read was the end of the block, not a line, for images without a row count) and `FinishBlock()` (skips an end of block and gives the bytes read). `BlackIs1`, `DamagedRowsBeforeError` and the choice of coding from `K` are the filter's own few lines over `ReadLine`'s result and belong to the PDF filter epic. No faster path: the decoder already matches libtiff.

## Decisions for the owner

- Owner choice: JBIG2 is a public image codec, not only an internal filter. Recommended and taken: the segment layer serves both, and `.jb2` files exist in document archives.
- Owner choice: the PDF entry stays internal until the PDF module needs it elsewhere. Taken.
- Owner choice: damaged pages fail whole (D7) instead of delivering what was decoded. Taken: every other codec but TIFF fax and JPEG does so.
- Owner choice: the amendments' colour and twelve-pixel template are refused (D9). Taken: no reference exists.
- Owner choice: R4 is measured against PDFium (D14). Every page timed was also faster than jbig2dec once warm.

**Out of scope:** encoding; JBIG2 inside TIFF; the PDF filters themselves, with CCITT's `BlackIs1`, `K` and damaged row count (D15); the speed of `TiffCodec` on one-bit pages (the TIFF codec's own follow-up); partial recovery; the T.88 amendments of D9.

## Oracle and corpora

- `python3 tools/conformance/jbig2_build.py` builds jbig2dec 0.20, leptonica 1.85.0 and jbig2enc 0.32 and unpacks pypdfium2 5.16.0 into `~/.cache/darkraise-tools/jbig2/<key>`; every pin with its SHA-256 is in `tools/conformance/jbig2_tools.json`. `jbig2_reference.py compare FILE` shows each page in every decoder; `list` shows the segments.
- `conformance/jbig2` (gate `commit`, LFS, 2.0 MB, 288 rows): 118 SerenityOS files (BSD-2-Clause, T.88's Annex H stream among them), 4 jbig2enc files, 127 of `jbig2_writer.py` (generic regions and refinements of odd sizes and every template, moved adaptive pixels, clipping under every operator, skewed and skipped halftone grids, interleaved pages, stripes, a comment, eight refined symbols in Huffman text regions), 10 pages as PDF streams, 29 refusals. Regenerated files were identical. The generator needs poppler's `pdfimages` for the five `text-huffman-refine-*` rows PDFium gets wrong.
- `conformance/jbig2-full` (gate `nightly`, `generated`, 2.9 MB, 45 rows): the UBC and Apache PDFBox pages, fetched by pin because they state no licence.
- Huffman, text and symbol coding rest on SerenityOS's files (standard tables, custom tables, refinement and aggregation, every corner, transposition, reused contexts), so the writer codes only one refined instance in Huffman, for what those files leave out: growths past -2 to 1.

## Parts

Every part: rules of the session brief; ported files carry the three-line origin header with the URL, commit and licence of D1; tests are xUnit under `tests/Darkraise.Tests/Imaging/Codecs/Jbig2`, expected values from the corpus or T.88.

### Part 1: Procedures (step 1, about 3,000 lines with tests)

- Owns: `src/Darkraise/Imaging/Codecs/Jbig2/{Jbig2Bitmap,Jbig2Procedures,Jbig2HuffmanTable}.cs` and new `Jbig2{Arithmetic,Generic,Refinement,Symbol,Text,Halftone,Huffman,Integer,Bit}*.cs` there; `src/Darkraise/IO/Compression/CcittFaxDecoder.cs` (D15's three additions only); tests `tests/Darkraise.Tests/Imaging/Codecs/Jbig2/Procedures/**`, `tests/Darkraise.Core.Tests/IO/Compression/CcittFaxBlockTests.cs` (on `Darkraise.Testing`, beside `CcittFaxTests`).
- Implements: `Jbig2Bitmap.Fill` and `Compose`, `Jbig2Procedures`, `Jbig2HuffmanTable`. Reads: `Jbig2Work`, `Jbig2Parameters`, the spike `probe/GenericSpike.cs` in the session's lane `jbig2`.
- Ports, at D1's commit (`jbig2_` files): `arith_decoder.cpp` 60-133, `arith_int_decoder.cpp`, `bit_stream.cpp` 20-208, `grd_proc.cpp` 23-628 (start from the spike), `grrd_proc.cpp` 21-536, `huffman_table.cpp` 21-297, `huffman_decoder.cpp`, `sdd_proc.cpp` 33-495, `trd_proc.cpp` 63-446, `pdd_proc.cpp`, `htrd_proc.cpp` 20-170, `image.cpp` 359-623; from `context.cpp` only the symbol identifier table 1212-1275. Changed from the origin: D1's list; aggregate instances read one growing symbol list and one fixed code length instead of a list and a table rebuilt for each symbol; a refined Huffman symbol's data is the declared number of bytes, not what the coder read.
- Tested alone: a test-only reader that walks a file's segments for one procedure at a time over the corpus's single-region files (`generic-*`, `refine-*`, `halftone-*`, the `suite-bitmap-symbol*` files, `text-huffman-refine-*`) and compares the row hash; a named test of the `text-huffman-refine-*` rows (`A_refined_Huffman_symbol_lies_half_its_growth_from_the_corner`); T.88's Annex H.2 arithmetic sequence as literals; each cap and checkpoint of `Jbig2Work`; damaged data truncated at every byte.
- Reports: the hash result per corpus group; Release times for 042_1, 042_3, 042_21, 042_23 and `20123110003.jb2` beside PDFium's; the fuzz ledger's `ccitt-fax` campaign is void after the change to its source.

### Part 2: Segments and pages (step 1, about 1,300 lines with tests)

- Owns: `src/Darkraise/Imaging/Codecs/Jbig2/{Jbig2Document,Jbig2Work,Jbig2Parameters}.cs` and new `Jbig2{Segment,Page}*.cs` there; tests `tests/Darkraise.Tests/Imaging/Codecs/Jbig2/Segments/**`.
- Implements: `Jbig2Document`. Changes a contract file only for a defect, and reports it at once, because part 1 compiles against it.
- Own work from T.88 7.2 to 7.4; behaviour to compare with, not to port: PDFium `context.cpp` 226-1193. Covers both organisations, long reference lists, 32-bit page associations, unknown lengths, every header, the charge on referred symbols (D6), the kept dictionaries (D12), table selection in reference order (7.4.2.1.6, 7.4.3.1.6), context reuse, intermediate regions, refinement of the page itself, operators and default pixels, stripes, D7 to D10.
- Tested alone: the segment list, page sizes and every parameter record of the corpus files against literals; the `refuse-*` rows, 23 of which fail in the headers and `refuse-symbols-referred-too-often` in the charge; page assembly through a test seam that stands in for `Jbig2Procedures`; with it too, several page 0 dictionaries under a small `MaxDecompressedBytes`: the pages give the same result in either order, and what is kept stays inside the bound; the interleaved, random access and embedded rows with part 1's files once they compile.
- Reports: every refusal row with its exception; which rows wait for part 1.

### Part 3: Integration (step 2, after both, about 1,000 lines)

- Owns in the epic: `src/Darkraise/Imaging/Codecs/Jbig2/{Jbig2Codec,Jbig2Rows}.cs`, `tests/Darkraise.Tests/Imaging/Codecs/Jbig2/*.cs` (not its two subfolders), `tests/Darkraise.Imaging.Testing/Fuzzing/Jbig2DecodeTarget.cs`, `tests/assets/verification/fuzz/jbig2-decode/**`, `tools/benchmarks/pdfium_jbig2_bench.c`, and fixes in both parts' files after they end.
- Shared files it edits: `CodecRegistry.cs`, `KnownSignatures.cs`, `THIRD-PARTY-NOTICES.md`, `tests/assets/verification/register.json` (`conformance.jbig2`, `conformance.jbig2-full`, `fuzz.jbig2-decode`), `tolerances.json` (`conformance/jbig2`, 0), `conformance/README.md`, `.gitignore`, `tools/conformance/generate.py` (two `values` entries, and `pdfimages=poppler-utils` in `--tools` for `jbig2`), `tests/Darkraise.AotTests/Modules/CodecChecks.cs` (and `CheckRegistry.cs` if the checks get a class of their own, as TIFF's did), `FuzzTargets.cs`, `tests/Darkraise.Benchmarks/rows.json` with `tools/benchmarks/run.py`, `src/Darkraise/Imaging/README.md`, `CLAUDE.md`, the asset sweep's `SweepFormats.cs` and `Readers.cs`.
- Closed lists to update: `ModuleGuardTests`, `CodecRegistryResolutionTests`, `CodecRegistryFrameTests`, `CodecDocumentationTests`, both `CodecArchitectureAcceptanceTests`, `shared-codec-primitives.acceptance.cs`, `AssetClassificationTests`, `ImagePreviewProviderTests`, `ServingDecoderTable`, `PortedFileHeaderTests`, `serving-pipeline.acceptance.cs`; `fuzz-harness.acceptance.cs` (the target ids and each target's exceptions) and the fuzz lines `tools/tests/test_workflows.py` holds against the workflows; the count of AOT checks, 229 before wave B, in `CheckRegistryTests`, `portable-tests.yml` (twice) and `ci.yml` (twice).
- Tests: `Jbig2ConformanceTests` (every row of both `cases.json` files, with the caps of `DecodeLimits.Default`), `Jbig2CodecTests` (identify, frames, regions, sinks, cancellation), `ReadmeJbig2Tests`, the fuzz target's replay, three benchmark rows (generic, symbol text, MMR).

## Acceptance

- A1 (asked 1, 2, 3, 4): every page of `conformance/jbig2` equals its reference exactly, through the codec and, for the `embedded-*` rows, through `OpenEmbedded` — `Jbig2ConformanceTests`.
- A2 (asked 1): the 45 rows of `conformance/jbig2-full` pass — `python3 tools/conformance/generate.py jbig2-full --materialize tests/assets/verification/conformance/jbig2-full`, then `Jbig2ConformanceTests` with `DARKRAISE_CONFORMANCE_GATES=nightly`.
- A3 (asked 5, 6): each `refuse-*` row fails with its own exception, within 1 s (the two `refuse-symbols-empty-*` rows, which run until the budget ends, within 5 s) and without an allocation above 16 MiB; cancellation stops each loop of `Jbig2Checkpoint` — `Jbig2ConformanceTests`, `Jbig2LimitsTests`.
- A4 (asked 7): `jbig2-decode` is registered and replays, 30 s of local fuzzing find nothing, and a 61-minute campaign is clean — gate 4.
- A5 (asked 8): the three benchmark rows are at most twice PDFium's time — a `bench=true bench_rows=jbig2.*` dispatch.
- A6 (asked 9): both corpora regenerate byte for byte — `python3 tools/conformance/generate.py jbig2 <new dir>` and `--verify`.
- A7 (asked 10): `PortedFileHeaderTests` passes and `THIRD-PARTY-NOTICES.md` holds PDFium's and SerenityOS's texts.
- A8 (asked 11): no CS1591 and `ReadmeJbig2Tests` holds the sample — gate 8.
- A9 (asked 12): `darkraise-aot` decodes a generic, a symbol and a halftone page — gate 5.
- A10 (R23, D15): Group 3 and Group 4 lines with byte alignment, an image without a row count and the bytes read — `CcittFaxBlockTests`; TIFF's rows unchanged — `TiffCorpusTests`, `CcittFaxTests`.
- A11 (asked 6): pages that share dictionaries of page 0 decode alike in either order and keep no more than D12 allows — `Jbig2KeptDictionaryTests`.

## Gates

- 1, 2, 3 (reads no `cases.json` corpus) and 12 at the end; 4, 6 and 14 through the nightly sweep; 5, 15 and 16 on the push run; 7 and 8 in the review; 11 as the merge requires; 17 because the sweep's formats change.
- 13 because core changes (its scenes run in the push run). Not called for: 9 (no data change), 10 (a milestone close), 18 (nothing drawn changes).
- Focused checks while building: the lane's `FullyQualifiedName~Jbig2`, and `~CcittFax`.

## Log

- 2026-12-23: contracts, tools, both corpora and the spike written. While comparing refinements PDFium seemed to refuse some pages; the cause was our harness freeing the document's buffer too early, and with that fixed it matches every bitmap.
- 2026-12-23: a critic's seven findings, each checked. Taken: the Huffman refinement defect (eight corpus rows, five against PDFium; D1, D13); the two endless loops (`ClassUnits`, two checkpoints, two refusals; 1,024 units a turn instead of the proposed 64, so the budget ends them in two million turns instead of 34 million); the charge on referred symbols (D6, a refusal); the bound on kept dictionaries (D12), measured in units of work instead of bytes held, so that one number bounds both; the coder's home (D11); the closed lists of Part 3, with the workflows' check count added. Added beside them: arithmetic contexts are charged, because each dictionary that retains them holds 72 KB for about 30 bytes of file.
- 2026-12-23: the finding that the CCITT work is missing is taken in part. D15 adds what the decoder lacks for PDF, inside Part 1. No CCITT part and no faster Group 4 path: measured warm against libtiff the decoder is not slow, `TiffCodec` around it is.
