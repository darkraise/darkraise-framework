# Resampling and colour: CI evidence

Plan: docs/dforge/plans/2026-12-09-resampling-colour.md, Task 25. Branch auto/resampling-colour, pushed as feat/resampling-colour.

## Fuzz floor before the campaign

`python3 tools/gates/fuzz_floor.py` at 7db8fe738 (after the merge of master, 2026-12-10), exit 1:

```
png-decode: 3706.8 s at 27934bd
jpeg-decode: 3704.7 s at f6bc348
gif-decode: 3658.9 s at 7de40d4
webp-decode: 3659.7 s at c749b09
bmp-decode: 3660.5 s at cd2396f
ico-decode: 3660.5 s at ba9e396
tga-decode: 3661.0 s at aebf826
pnm-decode: 3660.9 s at 44ed5f4
qoi-decode: 3661.0 s at b8e4aa2
icc-profile: below floor — no valid ledger line
tiff-ifd: 3660.7 s at 8f3342d
riff: 3660.9 s at c75d26e
isobmff: 3660.6 s at b0031db
data-postgres-messages: 3660.4 s at 6c6dd94
data-postgres-values: 3660.6 s at a021d5a
data-postgres-scram: 3661.0 s at 8ead395
data-postgres-connstring: 3660.9 s at 0d26bb9
```

Gates at 7db8fe738: `no new project`; `conformance pending: none (no format touched)`.

## Runs

- Push run 48474065324 at 7db8fe738: failure, in `Tool tests` alone (jpeg a20 and png_apng A20FuzzLedger, the fuzz floor before the campaign); the step runs first, so the later Linux steps were skipped. Superseded by the push run after the campaign.
- `references=icc:verify` 48474420526 at 7db8fe738: success (`Verify against the committed corpus`).
- `references=resample:verify` 48474574218 at 7db8fe738: success (`Verify against the committed corpus`).
- `windows=true macos=true` 48474251728 at 7db8fe738: failure, every red name expected.
  - Windows: `Build` and `Imaging editor tests` success (Tasks 14 and 17's edits compile; the Windows halves of A20, A22 and A23 pass: `ExportProfileWindowsTests`, `ExportGoldenTests`, `Filters_round_trip_by_name` are not among the failures); data steps success. `Core tests` red on the baseline names (WebPCodecQa a24, SimpleFormatsQa a25, GifCodecQa a24, PngApngQa a27 twice, DontStarve `AnimCorpusIndexTests.A_root_listed…`, `MalformedCorpusTests.MimetypeDeclaresUndersized…`), on A26, A27 and A28 (the evidence this commit adds) and on PngApngQa a26 (fixed in a408c32a5). `Win32UI tests` red on the four baseline TIFF metadata names and on `Win32UI.Tests.Git.WindowsProcessLauncherTests.A_child_started_meanwhile_does_not_hold_a_launched_processs_output_open` (Git, not this branch's code).
  - macOS: `Test` red on the same imaging names (core 33,762, 12 failed) and TestingPlatformTooling a1 and a7 (their nested runs fail on Git A7 and A12); `Framework tests (JIT)` red on Git A12 alone (4,566, 1 failed).
- `corpus=true` 48474730201 at 7db8fe738: failure in `Tool tests` (the fuzz floor before the campaign), `Corpus tests` skipped. Superseded by the dispatch after the campaign.
- `aot=true` 48474881660 at 7db8fe738: the three native legs success (win-x64 at v128 and at x86-64-v3, linux-arm64, osx-arm64: A8, A29); its `portable / linux` job red in `Tool tests` as above.
- `bench=true bench_rows=resample.*,colour.*` 48475044945 at 7db8fe738: success; baseline kept in `results.jsonl` (A28). Ratios managed/native: resample.lanczos3.down 6.57, resample.bicubic.down.linear 6.87, resample.mitchell.up 5.98, colour.rgb.matrix 6.74, colour.cmyk.table 4.24, colour.rgb.table16 11.46 (bar 2.0, not gated).
- `fuzz=icc-profile fuzz_minutes=61` 48474096401 at 7db8fe738: success, 3,660.5 s, 805,705 executions, no finding; ledger line taken (A27). The artifact's corpus (23 MB) is over the store's 8 MiB cap, so the store's corpus is unchanged. Floor after: `fuzz floor: met (17 targets)`.

After the campaign (head fd7a689cf):

- Push run 48483631629 at fd7a689cf: failure on baseline names only. `Tool tests` success (the floor is met); `Test` red on four names (PngApngQa a27 twice, TestingPlatformTooling a10, `MalformedCorpusTests.MimetypeDeclaresUndersized…` of runtime 10.0.16); `Framework tests (JIT)` and `Framework coverage` red on Git A12 alone; every other step success (AOT linux-x64 at v128 and x86-64-v3, framework NativeAOT and runs agree, data, data NativeAOT, data sample).
- `corpus=true` 48483711873 at fd7a689cf: failure in `Generate the nightly corpora` on a network timeout (`curl: (28)` after 120 s); dispatched again.
- `corpus=true` 48489727246 at fd7a689cf: failure in `Generate the nightly corpora` (`generate.py` usage error for `benchmark/resample`: the step took every generated register asset, the two benchmark corpora included); fixed in 4c64a88ec.

After the corpus step's fix (head 4c64a88ec):

- Push run 48493155701 at 4c64a88ec: failure on baseline names only. `Tool tests` success; `Test` (core 33,747, 7 failed) red on PngApngQa a27 twice, `MalformedCorpusTests.MimetypeDeclaresUndersized…`, TestingPlatformTooling a10, and a1, a7 and a14, whose nested runs fail on Git A12; `Framework tests (JIT)` (4,566, 1 failed) and `Framework coverage` red on Git A12; the NativeAOT framework host 4,566 with 0 failed; every other step success.
- `corpus=true` 48493235969 at 4c64a88ec: `Generate the nightly corpora` success, `Corpus tests` success (578, 0 failed, 42 skipped); `Test` red on four baseline names (PngApngQa a27 twice, `MalformedCorpusTests.MimetypeDeclaresUndersized…`, TestingPlatformTooling a10), the framework steps on Git A12.

After the second merge of master (data-mysql-driver; head 92e9146dc):

- Push run 48499366981 at 92e9146dc (gate 5): failure on baseline names only. `Test` (core 38,743, 3 failed: PngApngQa a27 twice, `MalformedCorpusTests.MimetypeDeclaresUndersized…`) and `Framework coverage` (Git A12); `Framework tests (JIT)` 4,566 with 0 failed, the NativeAOT host 0 failed; every other step success.
- `corpus=true` 48499449590 at 92e9146dc (gate 6): `Generate the nightly corpora` success, `Corpus tests` success (578, 0 failed, 42 skipped); `Test` red on PngApngQa a27 twice, `MalformedCorpusTests.MimetypeDeclaresUndersized…` and TestingPlatformTooling a1, a7, a10, a14; the framework steps on Git A7 and A12.
- Local integration check (ci-mirror) at 92e9146dc: core 38,780 with the plan's seven baseline names, framework host 4,588 with Git A12, tools/tests 2 failed (Data A18, a27).
