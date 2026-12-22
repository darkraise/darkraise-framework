# Verification: Portable TIFF codec

**Plan:** `docs/dforge/work/2026-12-22-1322-tiff-codec/plan.md` · **Branch:** `feat/imaging-tiff-codec` · **Head:** `fff9dcb` (not pushed) · **Date:** 2026-12-23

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
| 6 | WIC TIFF behind the portable codec in `AddWindowsCodecs()`, or skipped | not verified | The plan decided "skipped" (decision 2) and the code skips it; A6 needs a `windows=true` dispatch's TRX with `TiffWindowsRegistryTests`, `RegistryOpenTests`, `RegistryExportTests` and `ExportGoldenTests` passed and not skipped, and the branch is not pushed. On this host phase 9 ran what needs no WIC (`TiffWindowsRegistryTests` 1 passed, 2 skipped). Owner: merge `master`, push, `tools/ci-dispatch.sh windows=true`, read the four classes in its TRX and the corpus test's list of files only WIC decodes (decision 2's list). |
| 7 | Untrusted input: caps before allocation, cancellation per row or block, only the documented failure types | done and checked | `TiffLimitsTests` 28 (each D14 cap, the JPEG tile cap added in `6846dec` and shown to fail without the cap); cancellation in `TiffLimitsTests` (directories, bands, tiles, tall tiles), `TiffFaxTests` (fax lines), `TiffFrameTests` (later pages); the three failure types held by the `tiff-decode` oracle over every commit case, clean local campaigns, and `A_file_cut_anywhere_fails_with_a_file_format_exception_only` for `Identify`; gate 7 judged with line evidence (`evidence/verify-judge.md`). The two classes A7 names were not created; their tests live in the classes above (R1-F1). Gate 7's fuzz clause waits on gate 4 (row 8). |
| 8 | A fuzz target per decoder | not verified | `tiff-decode` and `ccitt-fax` are registered (`fuzz.tiff-decode`, `fuzz.ccitt-fax`), their replay rows pass (285 with `serving`'s), and a minute each on `fff9dcb` found nothing; the 61-minute campaigns of gate 4 need the nightly on the pushed branch. Owner: after the push, `gh workflow run nightly.yml --ref feat/imaging-tiff-codec`, then `python3 tools/fuzz/run.py take` for `tiff-decode`, `ccitt-fax`, `serving` and `avif-encode`, commit and push. |
| 9 | libtiff's output matched on a public corpus, bit-exact where lossless | done and checked | Gate 3: `conformance pending: none (ico, tiff, tiff-full)`; tolerance 0 (`tolerances.json`); `TiffCorpusTests` over both sets, 374 passed. Gate 6, the nightly's corpus leg, is on CI. |
| 10 | Origin headers and notices for ported code | done and checked | `PortedFileHeaderTests` 13, `TiffNoticesTests` 2 passed. |
| 11 | XML documentation and a README section with a runnable sample | done and checked | Gate 8 passes (`TiffCodec` in a folder where CS1591 is an error; `## TIFF` held by `ReadmeTiffTests`); `ReadmeTiffTests` 1, `CodecDocumentationTests` 25 passed; warnings 0 in both folders. The README's refused list is incomplete (R1-F3, Low). |
| 12 | The NativeAOT check app covers it | done and checked | `darkraise-aot` published with NativeAOT for linux-x64 and run: 229 passed, 0 failed on `d7f2ff3` and on `fff9dcb`, the three `Imaging/Codecs/Tiff` checks among them. The push run's `aot-app` job is on CI. |

## Gates

| Gate | Command | Result | Time |
|---|---|---|---|
| Quickest check | `tests/Darkraise.Tests/bin/Debug/net10.0/Darkraise.Tests --filter "FullyQualifiedName~Codecs.Tiff\|…\|FullyQualifiedName~TiffDecodeTargetTests"` | pass: 1,765 passed, 2 skipped on `d7f2ff3`; with the documentation, notices, sink and replay rows, 2,122 passed, 2 skipped on `fff9dcb` | 43 s; 42 s |
| 1 Branch contains master | `git merge-base --is-ancestor master HEAD && echo "contains master"` | fail (also at base: yes): `master` moved 50 commits past `9157dfb4a`; `git merge-tree` merges it without a conflict. Merging is the owner's in an auto run | 0 s |
| 2 No new project | `git ls-files 'src/*.csproj' \| LC_ALL=C sort \| diff - tools/gates/src-projects.txt && echo "no new project"` | pass | 0 s |
| 3 Conformance pending marks | `python3 tools/gates/conformance_pending.py` | pass: `conformance pending: none (ico, tiff, tiff-full)` | 0.3 s |
| 12 Ratchet held | `python3 tools/gates/ratchet_held.py` | pass: `ratchet: held (base 9157dfb)`, no `ruled:` or `note:` line | 0.6 s |
| Warnings | `tools/warnings.sh core src/Darkraise/Imaging/Codecs/Tiff src/Darkraise/IO/Compression` | pass: `total: 0` on both heads | 45 s; 76 s |
| NativeAOT publish and run | `dotnet publish tests/Darkraise.AotTests/Darkraise.AotTests.csproj -c Release -r linux-x64 …`, then `darkraise-aot --expect v128 --minimum-expected-checks 229` | pass: 229 passed, 0 failed on both heads | 164 s; 206 s |
| Local fuzzing, 30 s or more a target | `python3 tools/fuzz/run.py --target <id> --minutes 1 …` | `tiff-decode` pass on both heads; `ccitt-fax` fail on `d7f2ff3` (an `overcap` finding, G1, the target's budget), pass on `fff9dcb` | 72 s, 16 s; 73 s, 70 s |
| 7 Untrusted-input contract | review | pass on the code (the judge's line evidence for the TIFF and CCITT decoders); its fuzz clause waits on gate 4 | — |
| 8 Documentation | review | pass | — |
| Phase gates (after phases 4, 6, 7, 8, 9, 10; `test_workflows.py`) | as the plan's `## Gates` names them | pass in their phases (the Log); Verify's fixes reach only the TIFF conformance rows and the two fuzz targets, run again above; no workflow changed | — |
| 5, 15, 16 Push run, with `serving-memory` | `tools/ci-wait.sh --event push` | on CI: not pushed | — |
| Windows suites (A6) | `tools/ci-dispatch.sh windows=true` | on CI: not pushed | — |
| 4, 6 Nightly | `gh workflow run nightly.yml --ref feat/imaging-tiff-codec` | on CI: not pushed | — |
| Takes, the push run again, 13 Scene budgets | `python3 tools/fuzz/run.py take <artifact dir>` ×4; `python3 tools/gates/scene_budgets.py` | on CI: after the nightly | — |
| 14 Last sweep green | `python3 tools/gates/sweep_green.py` | on CI: rests on `master`'s nightly, or a branch nightly at the last commit | — |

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

**Low, listed and not fixed:**
- R1-F1, R4-F2: `plan.md:163`: A7 names `TiffMalformedTests` and `TiffCancellationTests`, which do not exist; for `Decode` the three-type rule is held only by the `tiff-decode` oracle and its replay of the commit cases (`TiffLimitsTests.cs:159` covers `Identify`).
- R1-F2: `src/Darkraise/Imaging/Codecs/CodecRegistry.cs:443`: D2a's other half, wrapping any other parameter name or frame 0 as `CodecFaultException`, has no test.
- R1-F3: `src/Darkraise/Imaging/README.md:992`: the refused list leaves out compression 32771, photometric 4 and CMYK above 16 bits; `TiffCodec.cs:15` lists fewer still.
- R4-F3: `tests/Darkraise.Tests/Imaging/Codecs/Tiff/TiffMetadataTests.cs:105`: no test reads `tiff.metadata-ignored` from `Decode` (added at `TiffCodec.cs:336`).
- R4-F4: `tests/Darkraise.Tests/Imaging/Codecs/Tiff/TiffTestFile.cs:202` (and `:157`): a big-endian BigTIFF count-1 LONG is written as 8 bytes and reads as 0; no caller decodes such a file yet.
- R4-F5: `tests/Darkraise.Tests/Imaging/Codecs/Tiff/TiffIdentifyTests.cs:54`: a refusal message without "page 0: " is checked only for "BitsPerSample".
- R4-F6: `tests/Darkraise.Tests/Imaging/Codecs/Tiff/TiffCorpusFloorTests.cs:23`: no floor entry requires planar YCbCr.
- R4-F7: `tests/Darkraise.Tests/Imaging/Codecs/Tiff/TiffCorpusFloorTests.cs:177`: the `pixelFormat` check reads the commit manifest only.
- R5-F3: `tests/Darkraise.Tests/Imaging/Fuzzing/CcittFaxTargetTests.cs:99`: "decodes without damage" is promised and not checked.
- R5-F4: `tests/Darkraise.Tests/Imaging/Fuzzing/TiffDecodeTargetTests.cs:158`: the worst seed runs under the 60 s theory deadline, not the harness's 10 s.
- R6-F1: `tools/conformance/tiff_reference.c:475`: division by zero for a planar multi-row file with RowsPerStrip 2^32-1.
- R6-F2: `tools/conformance/tiff_reference.c:855`: a looped chain prints `chain`, the last read's messages are dropped, and a page keeps at most 64 messages.
- R6-F3: `tools/conformance/tiff_generate.py:664`: no JPEG case in FillOrder 2 or in a single strip.
- R6-F4: `tools/conformance/tiff_reference.c:878`: the first proof reads with stop-on-error off.
- R6-F5: `tools/conformance/generate.py:528`: `generate.py tiff-encode --build-only` always fails.
- R6-F6: `tools/conformance/generate.py:4017`: the build cache key leaves out libjpeg-turbo's cmake options, `-O2` and the version define.
- F-new-1 (from the fixes): `src/Darkraise/Imaging/Codecs/Tiff/TiffJpegStream.cs:195`: a fill `FF` kept before a dropped APPn can join a stray byte after it into a marker that was not there (`FF FF E0 <APP0> D9` gives an early EOI).
- F-new-2 (from the fixes): `tests/Darkraise.Tests/Imaging/Codecs/Tiff/TiffLimitsTests.cs:687`: `MaxPixels` equals the 1,048,576 floor, so the test cannot tell the larger of the two from either one.
- F-new-3 (from the fixes): `tests/Darkraise.Tests/Imaging/Fuzzing/CcittFaxTargetTests.cs:109`: after a take, `inputs.Length > 40` needs 18 or more corpus units.

## Not in scope, noticed

- The plan's Log, phase 4: through the registry, `Decode` and `DecodeFrames` still wrap a codec's `ArgumentOutOfRangeException` for a region that misses a later frame in `CodecFaultException`; D2a covers `DecodeRegion` only, and ICO behaved so before.
- The plan's Log, phase 3: fuzz inputs on `master` that ESET flags as `Win32/Exploit.MS04-028` (`jpeg-decode`, `metadata-rewrite`, `metadata-read`); whether to remove them is the owner's call.
- R4's twice libtiff's time is missed by LZW (3.2 to 3.9 times) and Group 4 (24 times), as phase 10 measured under decision 3; no row is gated.

## Next

1. **Recommended:** Merge `master` into the branch, push it and run the CI gates of the plan's `## Gates` — gate 1 fails until the branch holds `master`, and A6, A8 and every CI row wait on those runs · `Continue /root/repositories/darkraise-framework-imaging/docs/dforge/work/2026-12-22-1322-tiff-codec/plan.md: merge master into feat/imaging-tiff-codec, push it with ALLOW_PUSH=1 and run the CI gates of its ## Gates.`
2. Fix the two Lows that change what is read or decoded before the branch lands — the README tells readers that refused files open (R1-F3), and a rare JPEG segment can end early (F-new-1) · `Continue /root/repositories/darkraise-framework-imaging/docs/dforge/work/2026-12-22-1322-tiff-codec/plan.md: fix R1-F3 and F-new-1 of verify.md.`
3. Once this epic is merged, plan wave B's next epic, the vector canvas — the programme plan builds wave B one epic at a time · `Plan the vector canvas epic of docs/dforge/plans/2026-12-16-portable-media-stack.md with dforge:planning.`
