# Verification: JPEG XL decode

**Plan:** `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` · **Head:** `1076601fe` (reviewed at `94096b38f`; fixes after it: see Review) · **Date:** 2026-12-18

## Choices made for the owner

| # | Choice | The question, and why this option | Not taken | What it affected | To change it |
|---|---|---|---|---|---|
| 1 | suite profiles compared tag by tag | D6 compares synthesised profiles with `reference.icc` byte for byte, but the suite's synthesised references come from an older libjxl (a 256-byte `cprt`, no `cicp`), which 0.11.2 cannot produce: those are compared tag by tag, every tag but `cprt` and `cicp` equal under D6's curve tolerance; every 0.11.2-made reference stays byte for byte | loosening the synthetic rows; dropping the suite rows from the check | A5, `JxlProfileTests`, the area runner `JxlConformance` | regenerate the suite references with 0.11.2, or rule byte equality for them |
| 2 | exact division, VarDCT peak 1e-4 | the port divides exactly as libjxl's scalar code does, djxl uses `rcpps` on x86, so synthetic VarDCT rows miss 3.815e-6 by up to 5e-5: the `vardct`, `filters` and `features` areas take peak 1e-4 (twice the largest measured), RMSE kept | `rcpps` on x86 (Intel and Arm would still miss); the suite's next limit (0.004) | A1, phases 6, 7, 9; `AREA_LIMITS` in `jxl_generate.py`, `areaLimits` in both `source.json` | tighten `AREA_LIMITS` after matching djxl's reciprocal |
| 3 | bike and progressive wait for patches | both carry patches over a reference-only frame, phase 9's work: they joined phase 9's check | patches in phase 7 | A1, phases 7 and 9 | none needed: both pass now |
| 4 | colour area: twice measured peak and RMSE | the colour area's XYB rows also miss the kept RMSE (PQ, DCI and HLG over 1e-4 peak), the same cause amplified by steep curves: peak 1.3e-3, RMSE 3e-5 | per-transfer limits; `rcpps` on x86 | A1, A5, phase 8, 14 rows | as choice 2 |
| 5 | spot row joins phase 10's check | `spot`'s second layer is a cropped, blended frame (phase 10); the row moved to the `animation` area, and the runner renders the reference's spot channels | crops and blending in phase 9 | A4, phases 9 and 10, `JxlConformance` | none needed: it passes now |
| 6 | fuzz seeds copied into stores | `run.py` reads seed directories flat and the conformance corpus keeps a folder per case, so the commit inputs are copied as `fuzz/jxl-decode/seeds/<id>.jxl` and the jbrd inputs into `fuzz/jxl-jbrd/seeds` (no LFS fetch in campaigns) | a recursive seed reader in `run.py`; an include line nothing reads | A8, `ci.yml` seed lines, `test_workflows.py` | a recursive seed reader, then drop the copies |
| 7 | serving holds JPEG XL to 3 frames | a 64-frame 256x256 animation, which serving's limits admit, requests 441 MB against serving's 64 MiB `BufferBudget`: serving decodes JPEG XL under `jxl-decode`'s limits (4,096 a side, `MaxFrames` 3), as it does AVIF | a larger `BufferBudget` for every format; a lower `jxl-decode` frame cap | A8, `ServingTarget.Limits`, `ServingTargetTests` | raise serving's budget or stream frames |
| 8 | subsampled modular YCbCr built, unreferenced | P03-F2 asked for LF frames of non-XYB images and modular YCbCr frames; both are built and checked against djxl at 4:4:4 (`synth-lf-frame-plain`, `synth-modular-ycbcr`), but no tool writes a subsampled modular YCbCr frame (cjxl never does; djxl refuses the same header rewrite with 4:2:0, 4:2:2 or 4:4:0) | a hand-written encoder for one frame form; keeping the refusal | A1, `JxlFrameDecoder.UpsampleChroma`, `as_modular_ycbcr` | add a row once an encoder writes such a frame |

Checked against the code: `AREA_LIMITS` in `tools/conformance/jxl_generate.py` holds the three VarDCT areas and `colour`; `JxlConformance.Check` compares a profile not written by 0.11.2 with `CompareTagByTag`; `ServingTarget.Limits` takes `jxl-decode`'s limits for JPEG XL.

## Asked items

| # | Asked | Result | Evidence or what is missing |
|---|---|---|---|
| 1 | VarDCT decode | done and checked | Release test line below (commit and nightly corpora): `JxlVarDctConformanceTests`, `JxlFilterConformanceTests`, `JxlColourConformanceTests`, `JxlFeatureConformanceTests` pass, every row within its limits (owner choices 2 and 4). LF frames of non-XYB images, gray ones included (N1, row `synth-lf-frame-gray`), and modular YCbCr frames decode (P03-F2); subsampled modular YCbCr is built but has no reference file (owner choice 8) |
| 2 | Modular decode | done and checked | `JxlModularCoreConformanceTests`, `JxlModularConformanceTests` pass: lossless rows exact, the rest within limits; effort 2's gradient table and float32 rows added in Verify (P05-F1) |
| 3 | Animation | done and checked | `JxlAnimationConformanceTests` (frames, crops, blending, `blendmodes`, `cmyk_layers`), `JxlIdentifyTests` (frame count, delays, and since Verify the loop count: row `synth-animation-loops`, 3 loops; it fails with a wrong recorded count) |
| 4 | Alpha and extra channels | done and checked | `JxlExtraChannelTests`, the area runner's extra-channel planes, spot colours rendered; since Verify the runner checks every delivered frame's `AlphaMode` (premultiplied on `alpha_premultiplied`, straight on every other alpha row) |
| 5 | HDR and the signalled colour encodings | done and checked | `JxlColourConformanceTests` (a modular and an XYB row of each encoding of D5, 10-16-bit PQ and HLG), `JxlColorTests`, `JxlProfileTests`, `JxlIccProfilesTests`; PQ and HLG profiles compared under D6 in the area runner too (P10-F1); owner choices 1 and 4 |
| 6 | Rebuilding the original JPEG from `jbrd`, bit-exact | done and checked | `JxlReconstructionTests`: `bench_oriented_brg`, `cafe`, `grayscale_jpeg` and the 13 `jbrd-*` rows byte for byte (Verify added `jbrd-icc-enumerated`, P08-F2), false without `jbrd`, nothing written for a damaged box |
| 7a | Untrusted input (R2) | done and checked | `JxlMalformedTests`, `JxlLimitsTests`, `JxlCancellationTests`, `JxlUninitialisedTests`, `JxlThreadingTests` pass. Gate 7 failed in review (uncharged histograms and coefficient orders, missing cancellation and caps) and holds after the fixes the judge confirmed; Verify added one-past rows for MA tree nodes, spline control points and area, patch references, a preview and a crop larger than the image, and cancellation rows for every D11 loop. Open Lows below (P04-F5, P05-F4, P06-F5, P08-F3, G-F4 and others) |
| 7b | A fuzz target (R3) | not verified | `jxl-decode` and `jxl-jbrd` registered with seeds (owner choice 6); replay rows, the peak-input budget test and serving's JPEG XL peak input pass. The Timing test `Worst_seed_runs_within_the_bound` fails when run alone: 4,470 to 4,640 ms against its 4 s bound, the same (4,495 ms) at the reviewed head `94096b38f`; it passes when `Worst_seed_passes_within_budget` runs first and warms the decoder, as in phase 13's check. The five campaigns of D17 and their ledger lines (gate 4) run only in a nightly. Owner: decide the bound (a warm-up run in the test, a faster decode or a 5 s bound), then push and dispatch `nightly.yml` on the branch, `tools/fuzz/run.py take`, `python3 tools/gates/fuzz_floor.py` |
| 7c | The libjxl conformance suite within its tolerances (R5) | done and checked | all 27 suite rows (nightly corpus materialized here) pass with none excluded; `JxlCorpusFloorTests` passes. Gates 5 and 6 on CI |
| 7d | Origin notices (R6) | done and checked | `PortedFileHeaderTests`, `JpegXlOriginTests` pass; `THIRD-PARTY-NOTICES.md` has the libjxl section. Lows P11-F1 and P11-F2 (its file list and where the suite pins live) are open |
| 7e | Documentation (R7) | done and checked | gate 8: CS1591 is an error under `Codecs/JpegXl`; `ReadmeJpegXlSample` and `CodecDocumentationTests` pass |
| 7f | NativeAOT with scalar and Arm paths for every SIMD kernel (R58) | not verified | linux-x64 locally: the publish has no warning and `darkraise-aot --expect v128` passes 212 checks; `SimdGuardTests` passes (since Verify counting JPEG XL and AV1 lanes, P09-F1). The four platforms (gate 10) run in the branch nightly's `aot=true` legs: owner pushes and dispatches it |
| 7g | The owner's 2026-12-14 rescope (ported vectors and outputs, fuzz hours in the nightly, an Opus review in Verify) | done and checked, fuzz hours on CI | djxl references for every row; the Opus review below; fuzz hours as row 7b |
| — | Subsampled modular YCbCr frames | gap | owner choice 8: built, checked only through its parts; closing it needs an encoder that writes such a frame |

## Gates

| Gate | Command | Result | Time |
|---|---|---|---|
| 1 Branch contains master | `git merge-base --is-ancestor master HEAD` | pass | 1 s |
| 3 Conformance pending | `python3 tools/gates/conformance_pending.py` | pass ("no format touched") | 1 s |
| 12 Ratchet held | `python3 tools/gates/ratchet_held.py` | pass (base `46a89b3`) | 1 s |
| Test line | `DARKRAISE_CONFORMANCE_GATES=commit,nightly tools/test.sh --project core -c Release "…JpegXl\|…Jxl\|…Fuzz\|…ServingTarget\|…CodecDocumentation\|…PortedFileHeader\|…ModuleGuard\|…SimdGuard\|…CheckRegistry\|…CodecRegistry\|…Serving.ServeBudget\|…Notices\|…Imaging.Tests.Metadata"` | on `575cf1211`: 25,805 of 25,811 passed, 2 skipped (two damaged metadata files no codec decodes), framework host 11 of 11; failed: the two known failures below, the Timing test (row 7b) and once `ServeBudgetTests.Resampling_bound_covers_its_rentals` (Lanczos3, "the meter saw nothing"), which passed with its whole class on the rerun | about 4 min |
| JPEG XL rows on the head | the same line narrowed to `ServeBudgetTests` and the JPEG XL area runners, limits, cancellation, uninitialised and `jxl-decode` target classes, on `1076601fe` | pass: 296 of 296 | about 2 min |
| Timing test alone | `…"FullyQualifiedName~JxlDecodeTargetTests.Worst_seed_runs_within_the_bound"` | fail: 4,470, 4,485 and 4,639 ms; 4,495 ms at `94096b38f`; passes after the budget test | 8 s |
| NativeAOT (local) | `dotnet publish tests/Darkraise.AotTests … -r linux-x64`; `darkraise-aot --expect v128` | on `1076601fe`: pass, no warning, 212 passed | about 6 min |
| Tool tests touched | `python3 tools/tool-tests.py tools/tests/test_conformance_values.py tools/tests/test_workflows.py tools/tests/test_fuzz_floor.py tools/tests/test_conformance_pending.py` | on `1076601fe`: pass, 95 tests | 2 s |
| 7, 8 Untrusted input, documentation | review | 7: fail in review, pass after the fixes; 8: pass | — |
| 2 No new project, 5 Push run (with 15, 16), 13 Scene budgets | `tools/ci-wait.sh --event push`; `scene_budgets.py` | on CI: the owner pushes | — |
| 4 Fuzz floor | `tools/fuzz/run.py take`; `fuzz_floor.py` | on CI: `jxl-decode`, `jxl-jbrd` and the voided `jxl-header`, `metadata-read`, `metadata-rewrite`, `xmp`, `serving` campaigns not run | — |
| 6, 10, 14 Full corpus, four platforms, sweep | `nightly.yml` on the branch | on CI | — |

Known failures, both before this epic: `CodecRegistryResolutionTests.Detect_IsContentOnlyAndAsksOnlyDecoders` (expects a 22-byte sniff; AVIF sniffs 32) and `ModuleGuardTests.Every_module_folder_has_a_check` (`Models/Editing` from `master`).

## UI

None: the plan has no `UI` acceptance line.

## Review

**Panel.** The diff `aa1269514..94096b38f` was reviewed in eleven parts (bitstream and container; codec surface,
colour and SIMD; frames; splines, patches, noise and render; modular; VarDCT decoding; VarDCT transforms; JPEG
reconstruction; AOT checks, test support and fuzz targets; the codec's tests; tools, workflows and documentation),
plus one reviewer for gates 7 and 8. The findings with their evidence are in
`docs/dforge/plans/2026-12-16-jpeg-xl-decode.review.md`.

**Rulings (dforge:judge-opus).** All 61 findings were confirmed and none refuted. After merging duplicates, 56 remain:
5 High, 14 Medium, 37 Low. The judge raised P04-F2 to High (stock cjxl gray output decoded to wrong pixels) and
lowered P02-F2, P06-F1, P09-F2 and G-F2 to Low. Gate 7 (untrusted input) failed in review; gate 8 (documentation)
passed.

**Fixed in Verify.** Every High and every Medium has a fix commit:

| Finding | Severity | Fix | Commit |
|---|---|---|---|
| P04-F2 with P03-F4, P04-F1 | High | gray frames cut to one plane; blending reads a one-plane slot | `a44eede3e`, rows `df709f4d2` |
| P03-F1 | High | LF frames default the extra channels' upsampling | `d7fef9d80` |
| P05-F1 | High | the gradient-only tree's clamped 64-bit property | `bcc6adf94` |
| P01-F1 with P06-F4, P05-F2, P01-F2 | High | histograms, coefficient orders, raw quant tables and reference rows charged; prefix codes over 32,768 refused | `de47ca810` |
| P02-F1 | Medium | `DecodeFrames` starts at `DecodeRequest.Frame` | `7a7edd482` |
| P03-F2 | Medium | LF frames of non-XYB images and modular YCbCr frames decode (owner choice 8 for subsampled YCbCr) | `bd64c4763` |
| P06-F2 | Medium | chroma AC contexts read the quant field at the channel's block | `871e28a7f` |
| P08-F2 | Medium | jbrd ICC segments from an enumerated encoding's profile | `3ab99b614` |
| P04-F4 | Medium | spline row index by counting sort, charged, with a checkpoint | `32c588111` |
| P08-F1 (G-F1) | Medium | token checked between jbrd segments and in the bundle's loops | `a9fa385bf` |
| P09-F1 | Medium | the SIMD guard counts JPEG XL and AV1 lanes at their widths | `6fd6cf21f` |
| P09-F3 | Medium | `jxl-decode`'s oracle requires whole deliveries | `5c038be25` |
| P10-F1 | Medium | PQ and HLG profiles compared under D6 in the area runner | `d616b936d` |
| P10-F3 | Medium | the area runner checks every frame's `AlphaMode` | `7047ae3f1` |
| P10-F2 | Medium | loop counts recorded and checked | `5173c187e` |
| P10-F4 | Medium | `GlobalSymbols` checks; rows for every D11 loop | `ac66f6b16` |
| P10-F5 | Medium | MA tree overflow is a limit; one-past rows for every D10 bound | `9de929375` |

**First confirmation (dforge:judge-opus, `94096b38f..9de929375`).** 15 fixed and 4 partial: P01-F1, P03-F2, P04-F4
and P05-F2 had no test that fails without their code, and lifting P03-F2's refusal opened a new High, N1 (a gray image
without XYB that has an LF frame crashed). The judge also found three new Lows: N2, N3 and N4.

**Second round (`0dba4374d..`).**
- N1 is fixed (`846379300`). Its row `synth-lf-frame-gray` threw IndexOutOfRangeException before the fix and matches
  djxl after it.
- P04-F4 and N4 are closed by tests (`027dda4b0`).
- P05-F2 is closed by a test (`575cf1211`).
- The two budget tests were checked by mutation: each fails with its charge removed.
- The second confirmation (dforge:judge-opus) marked all four fixed. It found one new Low, N5: the gray LF plane was
  copied to three after the frame's noise, splines and Gaborish ran, where libjxl copies before them. N5 is fixed
  (`1076601fe`), but only by reading, since no encoder writes such a frame.

**Open.**
- P01-F1: no test fails if a call site drops its `charge:`.
- New Lows N2 and N3:
  - N2: histogram charges are never released, so a long valid animation can exceed serving's 64 MiB.
  - N3: three entropy codes are still uncharged (up to about 6.7 MB for the ICC stream).
- The 33 Lows still open: P01-F3, P01-F4, P01-F6, P02-F2, P02-F3, P02-F4, P02-F5, P02-F6 (with G-F6), P03-F3 (with
  G-F8), P04-F3, P04-F5, P04-F6, P05-F4, P05-F5, P06-F1, P06-F3, P06-F5, P08-F3, P08-F4, P09-F2, P09-F4, P09-F5, P09-F6,
  P10-F6, P10-F7, P11-F1, P11-F2, P11-F3, P11-F4, G-F2, G-F4, G-F5, G-F7. Each is listed with its evidence in the
  review file.
- None of them breaks a valid file that cjxl writes. They are mostly missing caps or cancellation checks on hostile
  input, refusals that differ from libjxl's, and test or documentation gaps. G-F2 waits on the CI campaigns (row 7b).
