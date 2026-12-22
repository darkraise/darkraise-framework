# Verification: AVIF decode

**Plan:** `docs/dforge/plans/2026-12-16-avif-decode.md` · **Head:** `e099adc12` (reviewed at `1cb0ab30f`; fixes after it: see Review) · **Date:** 2026-12-17

## Choices made for the owner

| # | Choice | The question, and why this option | Not taken | What it affected | To change it |
|---|---|---|---|---|---|
| 1 | libaom test vectors in the nightly set, not the commit set | D12 puts the libaom vectors' small streams in the commit set, but libaom states no licence for its test data, and D13 (with the `webp-suite` precedent) keeps unlicensed test data out of the repository; D13 is the stricter approved rule | committing the vectors anyway | asked 7, A1: the commit gate's stream rows come from generated and composed streams and the item payloads; the vectors run only in the nightly corpus leg (`av1-streams-full`) | the owner rules the vectors' licence acceptable, then `av1_vectors.py` moves the small streams into `av1-streams` |

Checked against the diff: `tests/assets/verification/conformance/av1-streams` holds generated, composed and item-payload rows only; the libaom vectors are listed in `av1-streams-full`.

## Asked items

| # | Asked | Result | Evidence or what is missing |
|---|---|---|---|
| 1 | Decode AV1 intra frames at 8, 10 and 12 bits, film grain by default, an option to skip it | done and checked | `Av1StreamConformanceTests`, `AvifConformanceTests` (grain on and `ApplyFilmGrain = false`), `AvifCorpusFloorTests`, `AvifRoundTripDecodeTests` pass on the commit and nightly corpora: `DARKRAISE_CONFORMANCE_GATES=commit,nightly tools/test.sh --project core "FullyQualifiedName~Codecs.Avif" -c Release` → 18,597 of 18,597 passed. The CDEF fix for 128x128 superblocks has a failing case, `gen-sb128-smooth-cdef-d8`, which fails ("Y differs") with the reader at `1cb0ab30f` |
| 2 | Alpha | done and checked | `AvifConformanceTests` alpha rows, `HeifLayerContractTests` (C10), in the test line below |
| 3 | Grids | done and checked | `AvifConformanceTests` grid rows (reversed `dimg` included), `AvifGridTests` (region decodes read only the tiles they touch). A3's `iden` rows are held to dav1d's planes of the source item, since libavif decodes no `iden` (Log 2026-12-17) |
| 4 | Image sequences, delivered as frames | done and checked | `AvifConformanceTests` sequence rows (libavif's counts, delays, loops), `AvifSequenceDecodeTests`; the track's `clap`, `irot` and `imir` apply: `A_sample_entry_clap_crops_every_frame`, `Sequence_orientation_round_trips_through_the_sample_entry` |
| 5 | Untrusted input is safe: caps before allocation, cancellation, documented failure types | done and checked | `AvifMalformedTests`, `AvifLimitsTests` (each cap one past, by `Identify`, by `DecodeFrames` alone and in the AV1 layer itself, with no request as large as the smallest plane before the refusal; the frame cap before any sample walk; ICC caps on items and tracks), `AvifCancellationTests`, `AvifThreadingTests`. Gate 7 judged green by the review once the fixes were confirmed |
| 6 | A fuzz target | not verified | `avif-decode` and `av1-frame` seeds, replay rows and peak-input tests pass (the `Fuzz` part of the test line). The 61-minute campaigns and their ledger lines (gate 4) run only in a nightly, and `tests/assets/verification/fuzz/{avif-decode,av1-frame}/campaigns.jsonl` are empty; owner: push the branch, dispatch `nightly.yml` on it, then `tools/fuzz/run.py take` and `python3 tools/gates/fuzz_floor.py` |
| 7 | Output matches the reference decoder on a public corpus, bit-exact AV1 planes | done and checked | The commit and the nightly sets pass locally (row 1's command). Two nightly rows were the corpus generator's mistake, not the decoder's: it never applied C7 (`adb09d46c`); the HDR Chimera file (BT.2020 constant luminance) is refused as libavif's own conversion refuses it, with the difference recorded in `source.json`. Gates 5 and 6 still run on CI |
| 8 | Origin headers and notices for ported code | done and checked | `PortedFileHeaderTests`, `AvifPortOriginTests`, `AvifCorpusLicenceTests` pass; the review compared ten ported files with libaom and libavif: faithful, notices cover them |
| 9 | XML documentation and a README section with a runnable sample | done and checked | `ReadmeAvifDecodeTests` passes; the Release build has no CS1591 (warnings are errors in `Darkraise`). Listed Low: the README decode sample reads the `avif` stream of the encode sample above it, so it does not run alone |
| 10 | NativeAOT checks; every SIMD kernel with a scalar and an Arm path beside x86 | not verified | linux-x64: the NativeAOT publish has no warning and `darkraise-aot --expect v128 --module Imaging/Codecs/Avif --module Imaging/Codecs/Heif` → 35 passed. The Arm paths and the four-platform matrix (gate 10) run at the M8 close; owner: the `aot=true` dispatch then |
| 11 | Cancellation checks in HeifMeta's and IsoTrack's loops | done and checked | `HeifMetaTests`, `IsoTrackTests` (framework host, 30 of 30 in the test line) |
| 12 | The shared HEIF image layer, its contract tested | done and checked | `HeifLayerContractTests` (one test per C1-C14) and `HeifLayerContractGuardTests` pass in the test line; every layer change is in a `heif-layer:` commit (checked by the review) |
| A13 | Serving: the `avif` decode peak fits its share | not verified | runs only in the push run's `serving-memory` job; owner: push the branch |
| A14 | `avif.decode` benchmark row kept | not verified | a demo: owner dispatches `ci.yml` with `bench=true bench_rows=avif.*` and keeps the result in `tests/Darkraise.Benchmarks/results.jsonl` |

## Gates

| Gate | Command | Result | Time |
|---|---|---|---|
| 1 Branch contains master | `git merge-base --is-ancestor master HEAD` | fail: `master` gained 22 commits on 2026-12-17 (the data programme's SQL Server provider). It passed at `1cb0ab30f`; the wave run never merges, so merging `master` into `feat/imaging-wave-a` is the owner's | 1 s |
| 2 No new project | `git ls-files 'src/*.csproj' \| sort \| diff - tools/gates/src-projects.txt` | pass | 1 s |
| 3 Conformance pending | `python3 tools/gates/conformance_pending.py` | pass ("no format touched"; the AVIF sets have no `manifest.json`, checked by hand: no pending marks) | 1 s |
| 12 Ratchet held | `python3 tools/gates/ratchet_held.py` | pass (base `8edf3bb`) | 2 s |
| Test line | `DARKRAISE_CONFORMANCE_GATES=commit,nightly tools/test.sh --project core "…Codecs.Avif\|…Codecs.Heif\|…Fuzz\|…PortedFileHeader\|…IsoTrack\|…HeifMeta" -c Release` | pass: 40,479 of 40,479 and the framework host 30 of 30 at `b4259cae3`; after it, `Codecs.Avif` 18,597 of 18,597 passed at the head | about 25 min |
| NativeAOT (local) | `dotnet publish tests/Darkraise.AotTests … -r linux-x64`; `darkraise-aot --expect v128 --module Imaging/Codecs/Avif --module Imaging/Codecs/Heif` | pass: no warning, 35 passed | about 6 min |
| 7, 8 Untrusted input, documentation | review | pass after the fixes were confirmed | — |
| 5 Push run (with 15, 16) | `tools/ci-wait.sh --event push` | on CI: the owner pushes | — |
| 13 Scene budgets | `python3 tools/gates/scene_budgets.py` | on CI: starts its own run; after the push | — |
| 4 Fuzz floor | `tools/fuzz/run.py take`; `python3 tools/gates/fuzz_floor.py` | on CI: nightly campaigns not run | — |
| 6, 14 Full corpus, sweep | `nightly.yml` on the branch | on CI | — |
| 10 Four platforms | `ci.yml` `aot=true` | at the M8 close | — |

## UI

None: the plan has no `UI` acceptance line.

## Review

Nine part reviewers and one gate 7/8 and A8 reviewer (all `dforge:judge-opus`) on the epic's diff up to `1cb0ab30f` (nine parts), one `dforge:judge-opus` judge: 32 of 33 findings confirmed. Refuted: g7 F4 as a code finding (it is gate 4's row).

Fixed, each confirmed by the judge (three rounds on `1cb0ab30f..HEAD`):
1. A changed sequence header without a key frame (High): `caf54cf80`, `Av1SequenceChangeTests`.
2. A CDEF index covering several 64x64 units of a 128x128 superblock (High): `f7327a696`; its failing case `b4259cae3`.
3. The frame cap before the sample walk (High): `IsoTrack.AllSync` in `6bc413912`, used in `9961de564`; through the codec `a2a306781` (fails after 30 s with the old walk).
4. The nightly corpora decoded by no test (High): `3e86f035a`; the two rows that then failed were the generator's (C7), `adb09d46c`.
5. A track's `clap`, `irot` and `imir` ignored (Medium): `9961de564`; `7cc58f6e2`.
6. `TileAlpha` quadratic and not cancellable (Medium): `6bc413912`.
7. No oracle for `iden` (Medium): `3e86f035a`; Log line `4d41a5604`.
8. Size caps shown only through `Identify` (Medium): `75be7547e`, `a2a306781`, `99e5f9f7c`.
9. C8 tile and `ispe` mismatch tests (Medium): `6bc413912`.
10. ICC not charged to `MaxMetadataBytes` (Medium): `6bc413912`, `9961de564`; tests `f3a036b51`.

Lows found by the confirmation rounds and fixed on the owner's word: a track charged every `colr` box, nclx and auxiliary tracks' included (`e0a625f26`); a sequence header that changes only `color_description_present_flag` with unspecified values counted as changed, which libaom does not (`e099adc12`); no codec test of the frame-cap fix, of a track `clap`, and limit rows that skipped on Git LFS pointers (`a2a306781`, `7cc58f6e2`, `99e5f9f7c`, `bc780a797`). The last follow-up, `bc780a797`, and `e0a625f26` and `e099adc12` were not sent back to the judge.

**Low, listed and not fixed:** p1 F2 tile `widestSb` misses the last column (`FrameHeaderReader.cs`); p1 F3 `ref_order_hint` read and unused; p1 F4 / p2 F3 a second `OBU_FRAME_HEADER` (redundant header) not refused (`Av1Decoder.cs`); p4 F4 the inter fallback treats any `meta` as a primary (`AvifImage.cs`); p4 F5 / g7 F5 `(int)sample.Size` past 2 GiB (`AvifImage.cs`); p4 F6 `MaxAuxiliaryItems` + 1 with tile alpha (`HeifImageReader`); p4 F7 `Identify` ignores the alpha track's size; p4 F8 `lsel` and `a1lx` declared understood and never read (`AvifReader.cs`); p6 F3 track facts unchecked; p6 F5 threading test threads without a catch; p6 F7 the public `ApplyFilmGrain` untested on a grain case; p7 F2 C3 checks only a null colour; p7 F3 `HeifReaderCorpusTests` has no pointer check; p7 F4 CICP compared only when nclx is present; p7 F5 `ServingTarget`'s AVIF limits untested; p9 F1 the README decode sample is not self-contained; p9 F2 the bench row's two sides decode different files; g7 F6 OBU loops do not check the token; the mid-frame sequence-header refusal and `TileAlpha`'s cancellation have no test; a still image with a stray `moov` still has its colour track's ICC charged.

## Not in scope, noticed

- `master` moved during Verify (gate 1); the wave branch needs it merged before the push run.

