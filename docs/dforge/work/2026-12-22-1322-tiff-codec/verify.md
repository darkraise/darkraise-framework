# Verification: Portable TIFF codec

**Plan:** `docs/dforge/work/2026-12-22-1322-tiff-codec/plan.md` · **Branch:** `feat/imaging-tiff-codec` · **Head:** the commit that holds this file; Verify's own runs were on `fff9dcb`, the CI runs on the commits the rows name · **Date:** 2026-12-23

## Choices made for the owner

| # | Choice | The question, and why this option | Not taken | What it affected | To change it |
|---|---|---|---|---|---|
| 1 | Auto run | How should the plan be built: the recommended answer, for a plan of six sessions | This session; New session | every phase, no asked item | nothing left to change: the build is done |
| 2 | Follow libtiff's bogus byte counts | D6 derives StripByteCounts only when the tag is missing, but libtiff also repairs one uncompressed strip whose count is zero, short or past the file: the corpus is libtiff's rows, and the rule is D6's own derivation | refusing such a file under D10 | asked 1 and 7, phases 3-4: `LooksBad` at `TiffSegments.cs:383`, used at `:133`; case `stripbytecounts-short` decodes (checked in the manifest and the code) | drop the `LooksBad` repair and regenerate `stripbytecounts-short` as a refusal |
| 3 | Divisor 2 for the tiff row | A JPEG strip or tile could hold about twice the decoder's share in serving: divisor 2 is the table's rule for two whole-image buffers | handing the JPEG decoder what is left of the page's budget; a TIFF-side charge of the store | `ServingDecoderTable.cs`, `serving-memory.json`; replaced by choice 4, so not in effect (the row is divisor 1 at `fff9dcb`) | nothing: superseded |
| 4 | Hold the JPEG store in TIFF's budget (choice 3, revised) | Divisor 2 also halved the share of every decoder the table does not know, and `ServingTargetTests` then refused its JPEG XL peak: the TIFF codec holds the JPEG decoder's whole-segment store against what the call's charge leaves, which charges TIFF alone | divisor 2 | asked 7, D14, D18: `budget.Hold(WholeSegmentStore(headers), …)` at `TiffJpegStream.cs:77`, `TiffBudget.Hold` at `TiffSegments.cs:42`, the `tiff` row 53,248 / 381 / 1 (checked in the code and the table) | go back to divisor 2, or charge the store another way, and measure the row again |

## Asked items

| # | Asked | Result | Evidence or what is missing |
|---|---|---|---|
| 1 | TIFF decode: strips, tiles, BigTIFF, multi-page | done and checked | `TiffCorpusTests`, the conformance runner over `tiff` and `tiff-full` (materialized here), 374 passed; `TiffFrameTests` 8, `TiffRegionTests` 5 passed (a region of a larger second page through `CodecRegistry`); both before and after the fixes. The push run's `ConformanceTests` rows are on CI. |
| 2 | Compressions None, PackBits, LZW, Deflate, JPEG, CCITT G3/G4 | done and checked | `TiffCorpusTests` (every compression's cases equal libtiff's rows); `CcittFaxTests` 14 and `CcittFaxTableTests` 2 in `darkraise-core-tests`; `TiffFaxTests` 3; the JPEG APPn defect R2-F1 fixed in `e11da88`, held by four new `TiffMappingTests` rows. |
| 3 | Predictors; 1-32-bit integer and float; planar | done and checked | `TiffCorpusTests`; `TiffMappingTests` 58 passed (the depth/ pictures, hand-computed values, planar equal to chunky); `TiffCorpusFloorTests` 4. Two Lows narrow the floor (R4-F6, R4-F7). |
| 4 | CMYK, Lab, YCbCr | done and checked | `TiffCorpusTests` (`jpeg-cmyk`, the YCbCr and Lab cases); `TiffMappingTests` (YCbCr, Lab, the sRGB fallback, the RGB and CMYK APPn rows); `TiffLabTests` 5; `ImagePreviewProviderTests.CreatePreview_LabTiff_IsConvertedToSRgb` among 17 passed; `ConvertingSinkTests` 7. |
| 5 | TIFF encode: None, PackBits, LZW, Deflate; 8 and 16 bit | done and checked | `TiffEncodeTests` 55; `EncodeConformanceTests` 62 rows, `Tiff_encodes_to_its_recorded_hash` over `conformance/tiff-encode` (all ten formats in each compression); libtiff read every output as one page with no message (phase 8, `tiff_reference`). |
| 6 | WIC TIFF behind the portable codec in `AddWindowsCodecs()`, or skipped | done and checked | The plan decided "skipped" (decision 2) and the code skips it. Windows dispatch 51300039735 on `3f17d59d9`, read from its TRX: `TiffWindowsRegistryTests` 3, `RegistryOpenTests` 10, `RegistryExportTests` 11 and `ExportGoldenTests` 1 passed, none skipped. The first dispatch found a damaged file only WIC decodes (a cut Deflate strip); `bda14b2ad` lists it. |
| 7 | Untrusted input: caps before allocation, cancellation per row or block, only the documented failure types | done and checked | `TiffLimitsTests` 28 (each D14 cap, the JPEG tile cap added in `6846dec` and shown to fail without the cap); cancellation in `TiffLimitsTests` (directories, bands, tiles, tall tiles), `TiffFaxTests` (fax lines), `TiffFrameTests` (later pages); the three failure types held by the `tiff-decode` oracle over every commit case, clean local campaigns, and `A_file_cut_anywhere_fails_with_a_file_format_exception_only` for `Identify`; gate 7 judged with line evidence (`evidence/verify-judge.md`). The two classes A7 names were not created; their tests live in the classes above (R1-F1). Gate 7's fuzz clause is gate 4's (row 8). |
| 8 | A fuzz target per decoder | done and checked | `tiff-decode` and `ccitt-fax` are registered, their replay rows pass, and their campaigns of an hour each in nightly 51258981403 found nothing (the ledgers under `tests/assets/verification/fuzz`). |
| 9 | libtiff's output matched on a public corpus, bit-exact where lossless | done and checked | Gate 3: `conformance pending: none (ico, tiff, tiff-full)`; tolerance 0 (`tolerances.json`); `TiffCorpusTests` over both sets, 374 passed. Gate 6, the nightly's corpus leg, is on CI. |
| 10 | Origin headers and notices for ported code | done and checked | `PortedFileHeaderTests` 13, `TiffNoticesTests` 2 passed. |
| 11 | XML documentation and a README section with a runnable sample | done and checked | Gate 8 passes (`TiffCodec` in a folder where CS1591 is an error; `## TIFF` held by `ReadmeTiffTests`); `ReadmeTiffTests` 1, `CodecDocumentationTests` 25 passed; warnings 0 in both folders. The README's refused list is incomplete (R1-F3, Low). |
| 12 | The NativeAOT check app covers it | done and checked | `darkraise-aot` published with NativeAOT for linux-x64 and run: 229 passed, 0 failed on `d7f2ff3` and on `fff9dcb`, the three `Imaging/Codecs/Tiff` checks among them. The push run's `aot-app` job is on CI. |

## Gates

| Gate | Command | Result | Time |
|---|---|---|---|
| Quickest check | `tests/Darkraise.Tests/bin/Debug/net10.0/Darkraise.Tests --filter "FullyQualifiedName~Codecs.Tiff\|…\|FullyQualifiedName~TiffDecodeTargetTests"` | pass: 1,765 passed, 2 skipped on `d7f2ff3`; with the documentation, notices, sink and replay rows, 2,122 passed, 2 skipped on `fff9dcb` | 43 s; 42 s |
| 1 Branch contains master | `git merge-base --is-ancestor master HEAD && echo "contains master"` | pass: `master` was merged into the branch on 2026-12-23 | 0 s |
| 2 No new project | `git ls-files 'src/*.csproj' \| LC_ALL=C sort \| diff - tools/gates/src-projects.txt && echo "no new project"` | pass | 0 s |
| 3 Conformance pending marks | `python3 tools/gates/conformance_pending.py` | pass: `conformance pending: none (ico, tiff, tiff-full)` | 0.3 s |
| 12 Ratchet held | `python3 tools/gates/ratchet_held.py` | pass: `ratchet: held (base 9157dfb)`, no `ruled:` or `note:` line | 0.6 s |
| Warnings | `tools/warnings.sh core src/Darkraise/Imaging/Codecs/Tiff src/Darkraise/IO/Compression` | pass: `total: 0` on both heads | 45 s; 76 s |
| NativeAOT publish and run | `dotnet publish tests/Darkraise.AotTests/Darkraise.AotTests.csproj -c Release -r linux-x64 …`, then `darkraise-aot --expect v128 --minimum-expected-checks 229` | pass: 229 passed, 0 failed on both heads | 164 s; 206 s |
| Local fuzzing, 30 s or more a target | `python3 tools/fuzz/run.py --target <id> --minutes 1 …` | `tiff-decode` pass on both heads; `ccitt-fax` fail on `d7f2ff3` (an `overcap` finding, G1, the target's budget), pass on `fff9dcb` | 72 s, 16 s; 73 s, 70 s |
| 7 Untrusted-input contract | review | pass on the code (the judge's line evidence for the TIFF and CCITT decoders); its fuzz clause is gate 4's | — |
| 8 Documentation | review | pass | — |
| Phase gates (after phases 4, 6, 7, 8, 9, 10; `test_workflows.py`) | as the plan's `## Gates` names them | pass in their phases (the Log); Verify's fixes reach only the TIFF conformance rows and the two fuzz targets, run again above; no workflow changed | — |
| 5, 15, 16 Push run, with `serving-memory` | `tools/ci-wait.sh --event push` | pass on `190f56cae` (the branch's code but for the fixes after it); on the head: the run the push of this file starts | — |
| Windows suites (A6) | `tools/ci-dispatch.sh windows=true` | dispatch 51300039735 on `3f17d59d9`: every imaging, Win32UI and editor test passed; one test of the test framework failed, `TimeoutTests.A_body_that_will_not_stop_ends_the_run`, a 10 s limit on a loaded runner that this branch does not touch and that failed the same way on 2026-12-22 elsewhere | 44 min |
| 4, 6, 10 Nightly | `gh workflow run nightly.yml --ref feat/imaging-tiff-codec` | nightly 51258981403 on `5f6785150` found an allocation budget too small for a narrow AV1 frame (fixed in `3f17d59d9`) and stopped at the osx-arm64 publish's time limit (raised in `d71a6f590`); the full nightly on the head follows | — |
| Takes, 13 Scene budgets | `python3 tools/fuzz/run.py take <artifact dir>`; `python3 tools/gates/scene_budgets.py` | taken: the campaigns of nightly 51258981403 and of dispatches 51300045379, 51305682917 and 51305688086, with no findings in the kept ones; gate 13 runs on the head | — |
| 14 Last sweep green | `python3 tools/gates/sweep_green.py` | rests on the nightly of the head | — |

## UI

No acceptance line is marked `UI`.

**Demo list for the owner:** none.

## Review

Six `dforge:judge-opus` reviewers read the diff `9157dfb4a..d7f2ff3` without `tests/assets` and `docs/dforge` in six parts (decode structure; segments and samples; encoder, CCITT decoder and serving; the TIFF codec tests; the other tests; the tools and registers), and one `dforge:judge-opus` judge ruled on their findings and on G1, Verify's own fuzz finding (Opus by programme decision 7 and the owner's CLAUDE.md). Reports: `evidence/verify-review-1.md` to `-6.md`, `verify-judge.md`, `verify-judge-fixes.md`.

Confirmed and fixed, each fix confirmed by the judge:
- R2-F1 (Medium): `TiffJpegStream.CopySegment` stopped removing APPn segments at the first fill or stray byte, so a JFIF APP0 made an RGB page YCbCr and an APP14 of transform 2 made inks YCCK. `e11da88` finds each marker as libjpeg does; four `TiffMappingTests` rows failed before it.
- R4-F1 (Medium): no test reached D14's JPEG strip or tile pixel cap. `6846dec` adds one (a 1040x1040 tile on a 16x16 page), which fails against a mutant without the cap.
- G1 (Medium): the `ccitt-fax` target's 1 MiB budgets were 8 bytes short of the widest two-dimensional line's two run arrays. `b2c84e8` sets them to 1,048,584 bytes, corrects the remark, adds a theory and the repro.
- R5-F1 (Medium): the two targets' tests pinned a starting corpus that the plan's `take` replaces. `fff9dcb` holds the pin until the ledger has a campaign; a simulated take passes, and fails under the old rule.

Refuted: R5-F2 (the `tiff-encode` corpus's 62 rows pin all ten formats, so a format leaving `EncodeFormats` fails `Tiff_encodes_to_its_recorded_hash`); R6-F7 (the README's `generate.py tiff --build-only` works and builds the reader the encode check uses).

**Low, fixed after this report (2026-12-23, checked in a partial build, not by the full suites):**
- R1-F2: `CodecRegistryFrameTests` holds which region refusals of a codec pass `DecodeRegion` and which are wrapped, frame 0 included.
- R1-F3: the README's refused list names compression 32771, photometric 4, CMYK above 16 bits and the other refusals of `TiffPage`; `TiffCodec`'s remarks say what is read and point to it.
- R4-F3: `TiffMetadataTests` reads `tiff.metadata-ignored`, with its reason, from `Decode`.
- R4-F4: `TiffTestFile` writes a count-1 offset or pointer in its own type's size; both byte orders of BigTIFF now decode in `TiffIdentifyTests`.
- R4-F5: a refusal libtiff itself raises is checked against the tag its message quotes.
- R4-F6: the floor requires planar YCbCr with and without JPEG; the committed corpus already held both.
- R4-F7: the `pixelFormat` check reads the `tiff-full` manifest too.
- R5-F3: each fax seed's lines are decoded and are all whole, except in the cut and damaged cases.
- R5-F4: the worst `tiff-decode` seed runs under the 10 s a campaign gives an input.
- R6-F1: `tiff_reference` reads RowsPerStrip 2^32-1 as one strip a plane; the old build crashed on such a planar file.
- R6-F2: `tiff_reference` prints `loop` for a looped chain, the messages of the read that ends a chain, and every message of a page.
- R6-F4: the first proof reads with stop-on-error on; both corpora regenerate unchanged with it.
- R6-F5: `generate.py tiff-encode --build-only` builds the tool from the `tiff` pins.
- R6-F6: the build cache key holds libjpeg-turbo's cmake options, the compile flags and the version define.
- F-new-1: the fill bytes before a removed APPn go with it; the new `TiffMappingTests` row failed before and equals libtiff's pixels.
- F-new-2: the JPEG tile cap is tested with `MaxPixels` below and above the 1,048,576 floor, and with a tile of exactly `MaxPixels`.
- F-new-3: the seeds are counted on their own, and the corpus only has to hold a unit.

**Low, not fixed:**
- R1-F1, R4-F2: `plan.md:163`: A7 names `TiffMalformedTests` and `TiffCancellationTests`, which do not exist; for `Decode` the three-type rule is held only by the `tiff-decode` oracle and its replay of the commit cases (`TiffLimitsTests` covers `Identify`).
- R6-F3: the corpus still has no JPEG case in FillOrder 2 or in a single strip. The FillOrder 2 rule is now held by a `TiffMappingTests` row that libtiff agrees with, so a corpus case adds little. The single-strip rule differs from libtiff: a single JPEG strip taller than its page (a 16x16 frame, page height 8, RowsPerStrip 16) is refused here (the Log, phase 7), and libtiff 4.7.1 warns and crops it; D9's own text allows it too. Whether to accept it is open.

## Not in scope, noticed

- The plan's Log, phase 4: through the registry, `Decode` and `DecodeFrames` still wrap a codec's `ArgumentOutOfRangeException` for a region that misses a later frame in `CodecFaultException`; D2a covers `DecodeRegion` only, and ICO behaved so before.
- The plan's Log, phase 3: fuzz inputs on `master` that ESET flags as `Win32/Exploit.MS04-028` (`jpeg-decode`, `metadata-rewrite`, `metadata-read`); whether to remove them is the owner's call.
- R4's twice libtiff's time is missed by LZW (3.2 to 3.9 times) and Group 4 (24 times), as phase 10 measured under decision 3; no row is gated.

## Next

1. The gates that need this exact head: the push run (5, 13, 15, 16) and a nightly on the branch (4, 6, 10, 14). Then the branch is merged into local `master`; the owner pushes `master`.
2. Open for the owner: whether a single JPEG strip taller than its page is cropped as libtiff does, or stays refused (R6-F3).
