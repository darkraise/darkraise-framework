# Darkraise.Benchmarks

The portable benchmark harness: it times the engine's codecs, published with NativeAOT (`darkraise-bench`), against a
native reference doing the same work on the same bytes (libpng for PNG, libjpeg-turbo for JPEG), and records the managed/native ratio with the
host's fingerprint. It runs only from a `ci.yml` dispatch, on `ubuntu-24.04`. A hosted runner shares its
machine, so compare ratios from one run rather than timings across runs.

`tests/Darkraise.Imaging.Benchmarks` is a separate harness: the Windows editor benchmarks with their own targets,
run through `tools/bench-imaging.sh`. Nothing here changes it.

## Pieces

| Piece | Role |
|---|---|
| `tests/Darkraise.Benchmarks` (`darkraise-bench`) | the managed side of each row: `list`, and `run <row> --warmup <w> --passes <p> --options <json> <file>...`, printing one JSON object |
| `tools/benchmarks/png_bench.c` (`png_bench`) | libpng's side: `<decode\|encode> --warmup <w> --passes <p> --options <json> <file>...`, printing the same timing, checksum and `bytesOut` keys plus the library and zlib versions (and the deflate settings for encode); built by `run.py` on the runner |
| `tools/benchmarks/jpeg_bench.c` (`jpeg_bench`) | libjpeg-turbo's side of the JPEG rows: `<decode\|decode.progressive\|decode.scaled8\|encode\|encode.progressive> --warmup <w> --passes <p> --options {} <file>...`, printing the same keys plus the library version (and the quality, subsampling and progressive settings for encode); built by `run.py` on the runner |
| `tools/benchmarks/webp_bench.c` (`webp_bench`) | libwebp's side of the WebP rows: `<decode.lossy\|decode.lossless\|decode.alpha\|decode.anim\|encode.lossy\|encode.lossless> --warmup <w> --passes <p> --options <json> <file>...`, printing the same keys plus the library version; built by `run.py` on the runner |
| `tools/benchmarks/simple_bench.c` (`simple_bench`) | the side of the BMP, TGA, PNM and QOI rows (libnsbmp, stb, libnetpbm, `qoi.h`): `<decode\|encode>.<bmp\|tga\|pnm\|qoi> --warmup <w> --passes <p> --options <json> <file>...`, reading only the files of its format |
| `tools/benchmarks/pdfium_jbig2_bench.c` (`pdfium_jbig2_bench`) | PDFium's side of the JBIG2 rows: `decode.<generic\|symbol\|mmr> --warmup <w> --passes <p> --options {} <file>...`, reading only the files of its coding |
| `tools/benchmarks/openssh_bench.py` | OpenSSH's side of the remote rows: `build <out>`, `serve <dir>`, `check <dir>` and `stop <dir>` for the build and the server that `run.py` owns, and `<operation> --warmup <w> --passes <p> --options <json> <connection file>`, printing the same keys plus the client's version and the options it forced |
| `tests/Darkraise.Benchmarks/rows.json` | the row table: each row's corpus, native tool, operation, compare mode, options, bar and `gated` flag, and each native tool's source, build recipe and required tools |
| `tools/benchmarks/run.py` | the orchestrator: preflight, rounds, checks, statistics, report, job summary and ledger |
| `tests/Darkraise.Benchmarks/results.jsonl` | the ledger of kept baselines, one compact JSON line per dispatch |

## Protocol

- From 2026-11-28 the R4 rows measure x86-64-v3: `darkraise-bench` publishes for `linux-x64` and `win-x64` with
  `<IlcInstructionSet>x86-64-v3</IlcInstructionSet>`, so the 256-bit kernel paths run (shared codec primitives spec,
  Decision 7). On x64, `run.py` first reads the first `flags` line of `/proc/cpuinfo` and stops with a harness error
  naming every missing x86-64-v3 flag (`avx2`, `bmi1`, `bmi2`, `fma`, `abm`, `movbe`) before it starts the binary,
  which would otherwise fail at startup. Baselines kept before that date measured the SDK's default instruction set.
- The dispatch input `bench_build=default` publishes the managed side without that property, with NativeAOT's own
  instruction set, which is what an application gets that sets nothing. `run.py --build` puts the name into the report
  and the summary, and `ledger` takes no report but one of `v3`, so that no kept line has other kernels than the rest.
- The two sides are not built alike: the managed side runs at x86-64-v3, while `png_bench` is compiled with `cc -O2`
  against the distribution's libpng and zlib, whose versions differ by host (each report records them under
  `toolchain.natives`). `jpeg_bench` links libjpeg-turbo 3.1.4.1, which its recipe downloads, checks against its
  SHA-256 and builds static with SIMD (`-DWITH_SIMD=1 -DREQUIRE_SIMD=1`, so a runner without `nasm` fails the build).
- `BENCH_CPUINFO`, when set, names the file `run.py` reads the CPU flags and model name from in place of
  `/proc/cpuinfo` (the tests point it at a fixture file); the report records the path as `host.cpuinfoPath`, and an
  unreadable file is refused like unreadable flags.
- `run.py` runs only on Linux: on any other `platform.system()` it stops with a harness error before reading `/proc`.
- Every selected row runs `--rounds` rounds (default 5). Odd rounds run the managed side first, even rounds the native
  side first, so neither side always runs warm.
- Each process is pinned with `taskset` to one CPU, the highest in the job's affinity mask (`host.pinnedCpu`), or on a
  remote row with the key `cpus` to so many of the highest. Two CPUs are for a row that moves data over SFTP: `sftp` is
  two processes, itself and the `ssh` it starts, and the module moves data on two threads, so that one CPU would time how
  they take turns.
- Inside a process, the side runs the whole corpus `--warmup` times untimed (default 1), then `--passes` times timed
  (default 5), each pass timed on its own.
- `managedMs` and `nativeMs` are the medians of all timed passes of that side across its rounds; `ratio` is
  `managedMs / nativeMs`. A round's ratio is the median of its managed passes over the median of its native passes,
  and `spread` is the smallest and largest round ratio. An encode row's `sizeRatio` is the managed side's total
  encoded bytes over the native side's: an encoder that is fast because it compresses worse shows above 1.
- A row is over its bar when `ratio > bar`. Every row is `"gated": false` today, so a ratio over the bar is reported,
  not failed; a gated row over its bar fails the run.
- When the one-minute load average after the rows (`host.loadavgAfter`) is above 2.0, the harness's own pinned
  process plus one more, `run.py` prints a `::warning::` line: other work shared the host. The exit code does not
  change. A selection with a data row prints none: the server is part of the load.

## Same-work check

Both sides print a checksum of the pixels they produced: FNV-1a 64 over, for each image in input order, its width and
height as 4-byte big-endian integers, then its rows as RGBA 8-bit without stride padding, as 16 lowercase hex digits.
Each side checksums the output of its last timed pass, not a separate untimed run: decode checksums the pixels that
pass decoded, converted to RGBA 8-bit after the timing (`CodecRowHelpers.ChecksumOf`; `png_bench` expands grey and
adds an opaque alpha), and encode decodes what that pass encoded and checksums that. Every result of a row must carry
the same checksum (an `exact` row fails with `checksum mismatch: managed <x>, native <y>`), and an encode row of a
lossless native must match its corpus's decode row (a lossless round trip) when that decode row runs and passes in the
same dispatch; select both rows to get that check. The managed side must report `aot: true`. Each result names its
`side` and its `row`: the row id on the managed side and on a provider row's reference tool
(`data.<provider>.<operation>`), `<native>.<operation>` on any other native tool. Any difference fails the row; the
other rows still run.

## Report and ledger

`run.py` writes the report (`bench-report.json`, uploaded as artifact `bench-report` for 90 days) for every row
failure and harness error it reports (bad arguments, such as an unknown `--rows` id, exit 2 without one), and
`--summary` appends a Markdown table and a host line to the job summary (after a harness error, the error line and
the host line) and prints the same lines to stdout, so the job log holds them too. The fields are defined by `run.py`
itself (`run`, `host_block`, `report_row`, `summary_lines` and `ledger_line`):

- **Report:** `schemaVersion`, `build` (`v3` or `default`), `commit` (null when git fails), `runId` (`local` outside CI), `runAttempt`
  (`GITHUB_RUN_ATTEMPT`, or null), `startedUtc`, `protocol` (`rounds`, `passes`, `warmup`), `errors`, and:
  - `host`: `hostname`, `system`, `cpu`, `cpuinfoPath`, `logicalCpus`, `memTotalKb`, `kernel`, `os`,
    `virtualization`, `pinnedCpu`, `loadavgBefore`, `loadavgAfter`. It is filled before any check, so a report
    stopped by a harness error still names its host; off Linux the Linux-only facts are null.
  - `toolchain`: `cc`, `runtime`, `aot`, `simd`, and `natives` with each tool's `library` and `zlib`. A report stopped
    before any row ran holds `cc` only.
  - per row: `id`, `compare`, `managedMs`, `nativeMs`, `ratio`, `spread`, `bar`, `gated`, `overBar`, `sizeRatio`,
    `nativeSettings`, `bytesOut` (round one's sizes per side, encode rows only), `checksum`, `passesMs`, `stderr`
    (each side's last 20 non-empty stderr lines of round one) and `error`; `allocBytesPerOp` on the data and the remote
    rows, and `cpus` on a remote row that has the key. `bar` is null on a remote row without a bar. A remote row has
    `cpuSecondsPerPass` and `mibPerSecond` too, and one of SFTP `ratioWithoutConnect` and `missed` (§Remote rows).
- **Ledger line:** `commit`, `runId`, `runAttempt`, `startedUtc`, `hostname`, `cpu`, `pinnedCpu`, `virtualization`,
  `natives`, `runtime`, `simd`, `protocol`, and per row `id`, `managedMs`, `nativeMs`, `ratio`, `spread`, `sizeRatio`
  and `nativeSettings`, with `allocBytesPerOp`, `cpus`, `cpuSecondsPerPass`, `mibPerSecond` and `ratioWithoutConnect`
  where the report has them.

`python3 tools/benchmarks/run.py ledger <report.json> tests/Darkraise.Benchmarks/results.jsonl` appends one line and
refuses, leaving the file unchanged: a report it cannot read or that lacks a key, one with harness errors or an error
in a row without a provider, one whose build is not `v3` or has no name, one with data rows that is not marked `complete` (the run was cut off), a commit that is not 40 hex digits, a run id that is `local` or empty, a null host fact (`hostname`, `cpu`,
`pinnedCpu`, `virtualization`), a corrupt `results.jsonl` line, and a run id plus attempt already in the ledger (a
missing attempt counts as 1, so a re-run attempt is a new measurement). The job never writes to the repository: a
session downloads the report and commits the line. A data row that failed is kept with its `error` and no
`roundMedians`: it uses up a dispatch, and the verdicts beside it count.

Keep a ledger line for a baseline worth comparing against later: a codec change, a host upgrade, or a gate decision.
A routine dispatch needs none.

## Dispatching

Push the branch and wait for its push run to finish (`tools/ci-wait.sh`), and check that no other run of the
repository is queued or in progress, since another job on the host disturbs the timings. Then:

```bash
gh workflow run ci.yml --ref <branch> -f bench=true
```

The bench job refuses to run with any of the six other inputs set (`windows`, `macos`, `corpus`, `references`, `aot`
or `fuzz`), and a bench dispatch skips the portable suite. Download the report with
`gh run download <run id> -n bench-report -D <dir>`.

## Adding a row

1. **Managed side:** a row class under `Rows/` with an `Id` and a `Run(CodecRegistry, inputs, warmup, passes)`
   returning a `RowResult`, and its entry in `BenchCommand` (`list` and `run`).
2. **Native side:** an operation in an existing native tool, or a new tool with its `natives.<key>` entry in
   `rows.json`: `source`, a `build` recipe with `{source}` and `{out}`, and the `tools` it needs on the runner (the
   job's tool check installs or names them). `run.py` substitutes the placeholders already shell-quoted, so the
   recipe writes them bare (`cc -o {out} {source}`, never `"{out}"`). The key must match
   `^[A-Za-z0-9][A-Za-z0-9._-]*$` and each part of a tool spec `^[A-Za-z0-9][A-Za-z0-9.+_-]*$`. A lossy format's
   native sets `"lossy": true`, which skips the round-trip check of its encode rows against the decode row.
3. **Row entry** in `rows.json`: `id`, `corpus`, `native`, `operation`, `compare`, `options` (passed to both sides as
   JSON), `bar` and `gated`. An operation `encode` or `encode.<variant>` makes an encode row: both sides report
   `bytesOut`, and the report gives its `sizeRatio`. The compare mode is `exact` or `self`. Every round's checksum
   must equal its own side's round one in both modes; an `exact` row also needs the managed and native checksums to
   agree, and a `self` row does not compare the two sides, for work whose correct output differs between them (a
   resampler or colour engine against its reference within a tolerance the conformance corpus holds). The report's
   `checksum` is the managed side's. A row that checksums a raw output buffer uses `Checksum.OfBytes` over its bytes.
4. **Corpus:** a register asset in `tests/assets/verification/register.json` with `pathGlob` `benchmark/<dir>/**`,
   storage `lfs` and gate `milestone` (so no push fetches it), holding `benchmark/<dir>/source.json` (each file's
   `name`, `size` and `sha256`, with its `url`, or `derivedFrom` for a file made from another corpus) and the files in `benchmark/<dir>/images/`; the bench job fetches it with
   `tools/lfs-include.py --asset <id>`. A new source needs its notice in `THIRD-PARTY-NOTICES.md`.

## JPEG rows

Five rows time `JpegCodec` against libjpeg-turbo 3.1.4.1 on `benchmark.jpeg`, all `exact`, bar 2.0, not gated:

| Row | Work |
|---|---|
| `jpeg.decode` | decode the sequential files, djpeg's defaults (`JDCT_ISLOW`, fancy upsampling) |
| `jpeg.decode.progressive` | decode the progressive files |
| `jpeg.decode.scaled8` | decode the sequential files at 1/8 scale (`DecodeRequest.TargetSize` of an eighth of each side, rounded up) |
| `jpeg.encode` | encode the sequential files' pixels at quality 90, 4:2:0, baseline |
| `jpeg.encode.progressive` | the same with `jpeg_simple_progression` (`Progressive = true`) |

The rows share one corpus and each side gets its files without names, so both pick by frame type: `decode.progressive`
reads the progressive files (SOF2), every other row the sequential ones. The encode rows decode their inputs before
the timing. The corpus is the 24 `benchmark.png` photographs encoded by the managed encoder, which is byte-identical
to libjpeg-turbo, at quality 90 with 4:2:0 chroma, as `<name>.jpg` and `<name>-progressive.jpg`; its `source.json`
names each file's `derivedFrom` and the encoder settings. JPEG is lossy, so `natives.jpeg` sets `lossy` and the
encode rows are not compared with a decode row; their checksums still agree across sides.

## Resampling and colour rows

Six rows time the portable resampler and colour engine, all `self`, bar 2.0, not gated: the two sides agree only
within the conformance corpora's tolerances (`conformance.resample`, `conformance.icc`), so each side checksums the
raw bytes of its own output buffer (`Checksum.OfBytes`) and the sides are not compared.

| Row | Native | Work |
|---|---|---|
| `resample.lanczos3.down` | `stb-resize` | `Rgba8` 4000x3000 to 800x600, Lanczos3 |
| `resample.bicubic.down.linear` | `stb-resize` | the same with Bicubic in linear light |
| `resample.mitchell.up` | `stb-resize` | `Rgba8` 800x600 to 2000x1500, Mitchell |
| `colour.rgb.matrix` | `lcms2` | `Rgb8` 4000x3000 from Adobe RGB to sRGB |
| `colour.cmyk.table` | `lcms2` | `Cmyk8` 4000x3000 through a CMYK table profile to sRGB `Rgb8` |
| `colour.rgb.table16` | `lcms2` | `Rgb16` 4000x3000 through an RGB table profile to sRGB `Rgb16` |

Each pass is one call over the whole image: `Resampler.Resize`, or `ColorTransform.Transform` with the transform
built before the timing (relative colorimetric, black point compensation). `stb-resize` builds
`tools/benchmarks/resample_bench.c` against `stb_image_resize2.h` at the pin of `conformance/resample` (Lanczos3
through its filter callbacks, Bicubic as Catmull-Rom, linear light as its 8-bit sRGB type); `lcms2` builds
`tools/benchmarks/colour_bench.c` against Little CMS 2.19.1 at the pin of `conformance/icc` with only
`cmsFLAGS_BLACKPOINTCOMPENSATION`. Both fetch their pin through the conformance generators' cache and compile at
x86-64-v3, the managed side's instruction set. Each row's options name its sizes, formats, filter or profile kind, and
the natives accept only that exact text.

The corpora `benchmark.resample` and `benchmark.colour` are generated, never committed (register storage `generated`):
`python3 tools/benchmarks/resample_colour_corpus.py` writes PAM images of seeded gradients with noise (`--pin`
rewrites the committed `source.json` pins) and copies `builtin-adobe-rgb.icc`, `cmyk-lut16.icc` and `rgb-lut16.icc`
from `conformance.icc`. The bench job's `Generate the benchmark corpora` step runs it when the plan names either corpus.

## GIF rows

Two rows time `GifCodec` on `benchmark.gif`, both `exact`, bar 2.0, not gated:

| Row | Managed side | Native side (`gif_bench.c`) |
|---|---|---|
| `gif.decode` | `DecodeFrames` of every file, each frame composited as RGBA 8-bit | libnsgif 1.0.0, every frame composited and copied out of its canvas |
| `gif.encode` | `GifEncoderOptions` defaults (median cut, 256 colours, no dither, local tables) over each file's decoded frames | giflib 5.2.2 `EGifSpew` of the same frames, full screen, each with a table of its exact colours |

giflib has no compositor, so `gif.decode`'s native is libnsgif, which shows frames as a browser does. A file's
checksum covers all of its frames in order, and an encode row's checksum is that of its output decoded, so palette
order and frame layout do not matter. The encode rows decode their inputs before the timing. The native's `build`
line fetches the two archives `conformance/gif/source.json` pins, checks their SHA-256 and compiles their sources with
`gif_bench.c` in one `cc`. The corpus (`tools/benchmarks/gif_corpus.py`, through `gif-encode-host benchmark`) is the 24
`benchmark.png` photographs as stills, three 8-frame pans of a 384x384 window over the centre 512x512 crop of a
photograph first reduced to 256 colours, and one generated 60-frame sprite animation with sub-region (disposal 1) and
clearing (disposal 2) frames, all written with Wu at 256 colours and no dither, so every frame holds at most 256
colours and both encoders write it exactly; its `source.json` names each file's `derivedFrom` and the encoder settings.

## WebP rows

Six rows time `WebPCodec` against libwebp 1.6.0 on `benchmark.webp`, all `exact`, bar 2.0, not gated:

| Row | Work |
|---|---|
| `webp.decode.lossy` | decode the lossy stills (`VP8 `) to RGBA 8-bit; native `WebPDecodeRGBA` |
| `webp.decode.lossless` | decode the lossless stills (`VP8L`) |
| `webp.decode.alpha` | decode the lossy stills with alpha (`VP8X` with the alpha flag) |
| `webp.decode.anim` | decode every composited frame of the animations (`VP8X` with the animation flag); native `WebPAnimDecoder` (`MODE_RGBA`, no threads) |
| `webp.encode.lossy` | encode the lossless stills' pixels lossy at the row's `quality` 75 and `effort` 4 |
| `webp.encode.lossless` | the same, lossless |

Each side gets the files without names, so both pick by the first chunk and the `VP8X` flags. The encode rows decode
their inputs (the photographs, exactly) before the timing, take `{"quality": 75, "effort": 4}` as their options, and
encode with spec Ruling 12's configuration (`WebPConfigInit` defaults except quality, method and lossless, pictures
imported with `WebPPictureImportRGBA` into `use_argb = 1`); an encode row's checksum is that of its output decoded.
WebP encodes lossy, so `natives.webp` sets `lossy`.

The native's `build` line fetches the libwebp and optimized-routines archives `conformance/webp-encode/source.json`
pins, checks their SHA-256 with `sha256sum -c`, compiles libwebp with `-O2` and SIMD and run-time dispatch on (SSE2,
SSE4.1 and AVX2, each intrinsics file with its own `-m` flag, no `-march` and none of `notes.simdOffFlags`), compiles
optimized-routines' `exp`, `log` and `pow` with `-O2 -ffp-contract=off` and links them ahead of libm, as the
conformance reference does. The encode rows use that native because `source.json`'s `simdOnMatches` is true: libwebp
with SIMD on writes the same bytes as the SIMD-off reference the managed encoder matches (spec section 8). Were it
false, the encode rows would name a `webp-simd-off` native built the same way plus `notes.simdOffFlags`.

The corpus (`tools/benchmarks/webp_corpus.py`) is the 24 `benchmark.png` photographs encoded by that reference at
quality 75 and effort 4 as `<name>-lossy.webp`, `<name>-lossless.webp` and `<name>-alpha.webp` (lossy under a
generated elliptical alpha mask), three 8-frame lossy pans of a 384x384 window across a photograph's centre 512x512
crop, and one 60-frame lossless sprite animation over a 192x128 crop with a transparent hole; its `source.json` names
each file's `kind`, `derivedFrom` and options. `WebPSizeTargetTests` checks the spec's A18 size bars against it.

## Simple format rows

Eight rows time `BmpCodec`, `TgaCodec`, `PnmCodec` and `QoiCodec` on `benchmark.simple`, all `exact`, bar 2.0, not
gated. `rows.json` gives each the `operation` `decode.<format>` or `encode.<format>`, which `simple_bench.c` takes as
its first argument and names in its result (`simple.decode.bmp` for `bmp.decode`):

| Row | Managed side | Native side (`simple_bench.c`) |
|---|---|---|
| `bmp.decode` | decode every BMP to RGBA 8-bit | libnsbmp 0.1.7 |
| `bmp.encode` | `BmpEncoderOptions { Depth = Rgb24 }` | `stbi_write_bmp_to_func`, 3 channels |
| `tga.decode` | decode every TGA to RGBA 8-bit | `stbi_load_from_memory`, 4 channels |
| `tga.encode` | `TgaEncoderOptions { Kind = TrueColor24, Rle = true }` | `stbi_write_tga_to_func`, 3 channels, `stbi_write_tga_with_rle` 1 |
| `pnm.decode` | decode every PPM to RGBA 8-bit | libnetpbm 10.86.51 (`pnm_readpamrow` over `fmemopen`) |
| `pnm.encode` | `PnmEncoderOptions { Format = Ppm }`, raw | libnetpbm's `pnm_writepamrow`, raw `P6` |
| `qoi.decode` | decode every QOI to RGBA 8-bit | `qoi.h`'s `qoi_decode`, 4 channels |
| `qoi.encode` | `QoiEncoderOptions` defaults on an RGB 8-bit frame | `qoi_encode`, 3 channels, sRGB |

One corpus serves the eight rows and each side gets its files without names, so both pick a row's files by content:
a BMP starts with `BM`, a QOI with `qoif`, a raw PPM with `P6`, and a TGA, which has no signature, is every other file
(`SimpleInputs.FormatOf`, `format_of` in `simple_bench.c`); a row with no file of its format fails. The decode rows
deliver RGBA 8-bit inside the timing, as the four native decoders do. The encode rows decode their inputs before the
timing and encode with the settings the corpus was written with; an encode row's checksum is that of its output
decoded by the same side's decoder, so header layout and run-length choices do not matter. `qoi.encode` is the
exception: `qoi.h` fixes the choice among QOI's operations, so its `options` are `{"checksum": "bytes"}` and both sides
checksum the encoded bytes of every input in order (FNV-1a 64, no sizes) instead of pixels, which holds the managed
encoder to `qoi_encode`'s bytes. With `{}` the row checksums pixels as the others do; no other row takes an option.

No row of this corpus has the operation `decode`, so the same-work check's round trip between an encode row and its
corpus's decode row does not run here (it also skips any encode row whose `options` hold `"checksum": "bytes"`):
`BenchRowsTests` and `test_benchmark_corpus.py`'s `SimpleBenchBuildTests` assert instead that `bmp.encode`,
`tga.encode` and `pnm.encode` print their decode row's checksum.

The native's `build` line fetches the five sources `conformance/bmp`, `tga`, `pnm` and `qoi`'s `source.json` pin
(libnsbmp, `stb_image.h`, `stb_image_write.h`, Netpbm, `qoi.h`), checks each with `sha256sum -c`, compiles libnetpbm's
objects with the headers its make rules generate, as the conformance reference does, and links them and libnsbmp with
`simple_bench.c`; the `library` field names the four versions. The corpus (`tools/benchmarks/simple_corpus.py`,
through `simple-encode-host benchmark`) is the 24 `benchmark.png` photographs written by the managed encoders as
`<name>.bmp` (24-bit), `<name>.tga` (24-bit run-length, top-left origin), `<name>.ppm` (raw `P6`) and `<name>.qoi`
(3 channels, sRGB), 96 files; its `source.json` names each file's `derivedFrom` and `format` and the encoder settings.

## Serving and AVIF rows

Four rows time the serving pipeline and the AVIF codec, all `self`, bar 2.0, not gated (the serving spec's
Decision 12 and the AVIF decode plan's decision 3: their ratios are recorded, and the 2x judgement is M13's): neither
side's bytes are the other's, so each side checksums its own encoded files (`Checksum.OfBytes`, FNV-1a 64 over the
files in order), or for `avif.decode` its own decoded images (`Checksum.Of`).

| Row | Native | Managed side | Native side |
|---|---|---|---|
| `serve.jpeg.tiers` | `serve` | one `ImageServer.Serve` of the `benchmark.serve` JPEG to three WebP outputs, Fit into 2048, 1024 and 320 boxes, quality 75, effort 4, `MemoryBudget` 1 GiB | `serve_bench.c`: libjpeg-turbo 3.1.4.1's scaled decode, Little CMS 2.19.1, `stb_image_resize2.h` 2.51, libwebp 1.6.0 |
| `avif.encode.s6` | `avif` | `AvifCodec.Encode` of the first 8 `benchmark.png` photographs at quality 60, speed 6 | `avif_bench.c`: libavif 1.4.2's `avifEncoderWrite` with libaom 3.14.1, one thread |
| `avif.encode.s9` | `avif` | the same at speed 9 | the same at speed 9 |
| `avif.decode` | `avif` | decoding to RGBA 8-bit the files `AvifCodec` wrote of the same photographs at speed 6 | `avif_bench.c`: libavif 1.4.2's `avifDecoderReadMemory` with dav1d 1.5.3, one thread, and `avifImageYUVToRGB`, over the files libaom wrote at speed 6 |

`serve_bench` does what Serving plans for the request: each tier the Fit of the stored size (rounded half up), the
decode at the largest 1/d scale whose rounded-up size holds every tier (1/2 here), one Little CMS transform from the
embedded Display P3 profile to sRGB (relative colorimetric, black point compensation), and per tier a Lanczos3 resize
(edges clamped, not in linear light), the transform and a lossy WebP encode (`WebPConfigInit` defaults except quality
and method, `WebPPictureImportRGB` into `use_argb = 1`); the whole serve from the JPEG bytes is timed on both sides.
Its `settings` field names the tier sizes. The row's options are `{"tiers": [2048, 1024, 320], "quality": 75,
"effort": 4}`; the default `MemoryBudget` admits one WebP output near 2048, so the managed row raises it to time the
work rather than the refusal.

The AVIF rows decode their inputs (RGB 8-bit) before the timing and take `{"quality": 60, "speed": s, "photos": 8}`:
each pass encodes the first 8 photographs in the order `run.py` passes them, one still each, because a full speed 6
pass over all 24 would take most of the bench job. `avif_bench` converts with `avifImageRGBToYUV` (8-bit 4:2:0,
BT.601, full range, averaged chroma, `AvifEncoderOptions`' defaults) and sets the codec options the managed encoder
follows: `tune=psnr`, `enable-palette=0`, `enable-intrabc=0`, `enable-cdef=1` and `deltaq-mode=0`. The encode rows
report `bytesOut`, so the report gives each row's `sizeRatio`. `avif.decode` takes `{"quality": 60, "speed": 6,
"photos": 8}` and encodes the photographs so before the timing, each side with its own encoder: the same pictures at
the same settings, not the same bytes (the managed encoder's BD-rate is held within +5% of libaom's on average by
`conformance/avif-encode`); each pass decodes all eight files. It
measures whether the decoder needs more SIMD before inter prediction (R60) and is expected to miss dav1d's assembly.

`natives.serve` fetches libjpeg-turbo and libwebp as `natives.jpeg` and `natives.webp` do and `stb_image_resize2.h` and
Little CMS through the conformance generators' cache, and compiles `serve_bench.c` with Little CMS at x86-64-v3.
`natives.avif` unpacks libaom, dav1d, libavif, meson and ninja from the pins of `tools/conformance/avif_tools.json`
(with its libaom edits, which turn screen-content detection off as the port does), builds libaom and libavif with cmake
and dav1d with the pinned meson and ninja; unlike `avif_build.py`, whose generic C build serves the bit-exact vectors,
it builds libaom with its SIMD and run-time dispatch (which needs `nasm` and `perl`) and without its decoder, and dav1d
with its assembly (`nasm`), so libavif encodes through libaom and decodes through dav1d. The corpus `benchmark.serve` (`tools/benchmarks/serve_corpus.py`, Pillow 12.3.0)
is one 6000x4000 JPEG, quality 90 and 4:2:0, an 8x8 mosaic of 750x500 centre crops of the 24 `benchmark.png`
photographs (portrait ones turned first) with `conformance.icc`'s Display P3 profile embedded; its `source.json`
names the file's `derivedFrom`, layout and profile.

## JBIG2 rows

Three rows time `Jbig2Codec` against PDFium, the library its procedures are ported from, on `benchmark.jbig2`, all
`exact`, bar 2.0, not gated:

| Row | Work |
|---|---|
| `jbig2.generic` | decode the pages coded as one arithmetic generic region |
| `jbig2.symbol` | decode the pages coded as a symbol dictionary and a text region |
| `jbig2.mmr` | decode the pages coded as one MMR region |

Both sides give 8-bit gray. PDFium has no entry point for a JBIG2 file, so `pdfium_jbig2_bench.c` wraps each page in a
one-page PDF before the timing; a pass opens that PDF and takes its image with `FPDFImageObj_GetBitmap`, and a managed
pass opens the file through the registry. The native's `build` line unpacks `libpdfium.so` from the wheel
`tools/conformance/jbig2_tools.json` pins, the same library that gave the conformance corpus its pages, and the tool
declares the few functions it calls, because the wheel holds no header. Each side gets the files without names, so both
pick by the first text or generic region segment.

The corpus (`tools/benchmarks/jbig2_corpus.py`) is three A4 pages of text at 300 dpi, drawn in Noto Serif with the
uneven letter edges and the dust of a scan, each in the three codings: jbig2enc 0.32 writes the generic and the symbol
files, and the MMR data is libtiff's Group 4 strip. Its `source.json` names each file's `kind` and the SHA-256 of the
page PDFium decodes from it.

## Raw rows

`raw.dng-ahd` times `RawDecoder.DecodeCameraSpace`, from a camera's file to linear rows, against LibRaw 0.22.1's
unpacking and AHD interpolation, bar 2.0, not gated. `libraw_bench.py` runs `raw_reference time`, which
`tools/conformance/raw_build.py` builds at the pins of `conformance/raw-dng/source.json`; LibRaw's time leaves out opening
the file. The row compares `self`: LibRaw gives the whole picture and leaves the camera's balance in it. The equality of the
two at every sample is `conformance.raw-dng`'s part.

The corpus `benchmark.raw` is two camera files of raw.pixls.us (CC0): a Ricoh GR's, 4960x3280 at 12 bits in one lossless
JPEG strip, and a KanDao QooCam's, 4320x2160 at 16 bits in tiles of 256x240. They are fetched by the pins of its
`source.json`, never committed: `python3 tools/benchmarks/raw_corpus.py`, which the bench job runs when the plan names the
corpus.

`raw.cr3`, `raw.raf` and `raw.nef` time the same call, and LibRaw's side the same steps, on the makers' formats that take the
most work a sample: each reads its two files of `benchmark.raw-vendor`, one lossless and one lossy, of 13 to 30 MB (an
EOS 250D's and a PowerShot SX70 HS's CR3, an X-T3's and an X-T50's RAF, whose X-Trans sensors both sides interpolate in
three passes, and a D3's and a Z 6's NEF). Bar 2.0, not gated; the corpus is fetched as `benchmark.raw` is
(`raw_corpus.py raw-vendor`).

## HEIC rows

`heic.encode.slow` and `heic.encode.fast` time `HeicCodec.Encode` of the first 8 `benchmark.png` photographs at quality
60, without and with `Fast`, against `heic_bench.c`; both are `self`, bar 2.0, not gated, and take `{"quality": 60,
"photos": 8}`. The reference is Kvazaar 2.3.1, the encoder the managed one is ported from, built from the pin of
`tools/conformance/heic_encode_tools.json` as shipped, with the vector kernels it picks at run time, on one thread, at
the QP quality 60 means (20) and with the options of `conformance/heic-encode`. Both sides convert to 4:2:0 as libavif
does and write the same slices, so the rows compare time alone; `sizeRatio` differs from 1 only by the HEIF boxes and
the parameter sets. x265, with which most HEIC files are written, is not the reference: it is GPL.

## JPEG 2000 rows

Three rows time `Jpeg2000Codec` against OpenJPEG 2.5.4 on the first 8 `benchmark.png` photographs, bar 2.0, not gated,
one thread on both sides, as JP2 files with the settings the two encoders default to (six resolutions, 64x64 code-blocks,
one layer, one tile, the component transform):

| Row | Compare | Work of a pass |
|---|---|---|
| `jpeg2000.decode.lossless` | `exact` | decoding to RGBA 8-bit the files each side's own encoder wrote losslessly before the timing; both give the photographs' pixels |
| `jpeg2000.decode.lossy` | `self` | the same for files of a tenth of the photograph's size with the 9/7 wavelet |
| `jpeg2000.encode.lossless` | `self` | encoding the photographs losslessly; `bytesOut` gives the row's `sizeRatio` |

Their options are `{"photos": 8}`, and `{"photos": 8, "ratio": 10}` for the lossy row. `natives.jpeg2000` builds the
OpenJPEG that `conformance/jpeg2000/source.json` pins with its own CMake in Release (its SSE and AVX paths, `-O3` and
`-ffast-math`), so the ratios are against the library as its users run it, unlike `jpeg2000_build.py`, whose build serves
the bit-exact corpora.

## JPEG XL rows

Eight rows time `JpegXlCodec` against libjxl 0.11.2 on one thread, all `self` but `jxl.decode.lossless` (`exact`), bar 2.0,
not gated:

| Row | Options | Work of a pass |
|---|---|---|
| `jxl.encode.lossless.e3` | `{"photos": 8}` | the first 8 `benchmark.png` photographs losslessly at effort 3 |
| `jxl.encode.lossless.e7` | `{"photos": 2}` | the first 2 at effort 7, the default |
| `jxl.recompress` | `{"photos": 8}` | the first 8 `benchmark.jpeg` files, sequential and progressive, through `TryRecompressJpeg` |
| `jxl.encode.d1.e3`, `.e5` | `{"photos": 8}` | the first 8 photographs at distance 1 |
| `jxl.encode.d1.e7` | `{"photos": 4}` | the first 4 at distance 1 and effort 7 |
| `jxl.decode.lossless`, `.d1` | `{"photos": 8}` | decoding to RGBA 8-bit the files each side's own encoder wrote at effort 7 before the timing |

The slow rows take fewer photographs so that a pass stays within a few seconds. `natives.jxl` builds the source that
`tools/conformance/jxl_encode_tools.json` pins as it is released, with cmake in Release and the vector code libjxl picks at
run time; `jxl_encode_build.py`, whose patched build fixes one target without fused multiply-add, serves the bit-exact
corpus instead. The encode rows report `bytesOut` on both sides. A lossless `sizeRatio` is 1 but for the files' order of choices with fused
multiply-add; `conformance/jpeg-xl-encode` holds the sizes and the quality of the lossy ones.

## TIFF rows

Two rows time `TiffCodec` decoding the first 8 `benchmark.png` photographs to RGBA 8-bit (`{"photos": 8}`) against libtiff
4.7.1's `TIFFReadRGBAImageOriented`, both `exact`, bar 2.0, not gated. `tiff.decode.lzw` reads the files each side's own encoder
wrote with LZW and the horizontal predictor before the timing; `tiff.decode.onebit` reads uncompressed one-bit pictures, white
where the photograph's green is at least 128. `natives.tiff` builds the libtiff that `conformance/tiff/source.json` pins with
its own cmake in Release, without the other codecs' libraries.

## Data rows

The 52 `data.<provider>.<operation>` rows (providers `postgres`, `mysql`, `sqlserver`, `sqlite`; thirteen operations
each, `orm.coldstart`, `orm.bykey`, `orm.list`, `orm.list-tracked`, `orm.page`, `orm.projection`, `orm.insert`,
`orm.update`, `orm.projection-wide`, `orm.blob`, `driver.bykey`, `driver.list`, `driver.insert`) time the data module
against EF Core 10 and each provider's ADO.NET driver on the same server. The options and units of work of the first
ten are in the data benchmark rows spec (`docs/dforge/specs/2026-11-29-data-benchmark-rows-design.md`, §3.1). The
other three: `orm.update` (`{"batch":100,"batches":10}`) loads 100 tracked rows of `bench_insert`, adds one to
`visits` and saves; `orm.projection-wide` (`{"rows":1000,"queries":20}`) reads eight columns into an anonymous type;
`orm.blob` (`{"rows":16,"queries":20}`) loads 16 tracked arrays of 64 KiB and saves without a change. Every data row
is `"gated": false`, with a bar of 0.5 for `orm.coldstart` and 1.2 otherwise.

**Verdict.** A data row is judged by the 95 % bounds of its rounds' ratios, worked out on their logarithms: *within*
when the upper bound is at most the bar, *over* when the lower one is above it. Otherwise it gets five more rounds, up
to 15 (`--max-rounds`), once every row has had its first five, and none starts after `--minutes`; what is left is
*undecided*. With another `--rounds` than 5 there is no verdict. A gated row fails the run unless it is within its bar
and its reference had settled. A line in `tools/gates/data-speed-rulings.txt` is a new bar for a row of `rows.json`;
another `--table` has no rulings unless `--rulings` names a file. `run.py met results.jsonl [--provider <p>]` judges
each provider's newest kept commit and exits 0 only when every row is met.

**Reference tool.** `tools/benchmarks/efcore` (`efcore-bench`) is the native of every data row (`natives.efcore` in
`rows.json`). It is not in the solution, not packed, references no Darkraise project and links `BenchDataset.cs`,
`RowChecksum.cs` and `BenchProtocol.cs` from this project. `run.py` builds it on the runner with a framework-dependent
`dotnet publish -c Release -r linux-x64`: JIT on purpose, with no ReadyToRun, no trimming, tiered compilation and
dynamic PGO at their defaults, workstation GC and globalization on. Packages are pinned exactly in its project file.
Its MySQL side is Oracle's `MySql.EntityFrameworkCore` on `MySql.Data`, which is GPL with Oracle's exception: it is a
reference to measure against, never a source to port from.

**Connection file.** For each provider of the selection, `run.py` writes one `connection-<provider>.json` (mode 0600)
into its temporary directory from the servers file `tools/data/servers.py up` wrote:
`{"id","provider","host","port","user","password","database","tls"}`, or `{"provider":"sqlite","path"}` for SQLite,
whose file is `/dev/shm/darkraise-bench-<pid>.db` and is removed when the run ends. `tls` is `off` for every server
(Npgsql `SSL Mode=Disable`; MySql.Data `SslMode=Disabled` with `AllowPublicKeyRetrieval=true`; SqlClient
`Encrypt=false`, which still encrypts the login), so the rows measure the data path; a side that cannot honour the
value exits 2. Both sides take the file as their single input and the row's `options` unchanged.

**Tables.** `efcore-bench seed <connection.json>` runs once per provider per dispatch, untimed, before that provider's
first row. It never creates or drops a database: it drops and recreates `bench_customer` (10,000 rows from
`BenchDataset`, indexed on `(country, created)`), `bench_insert` (the same columns, emptied before each insert pass
and filled from the first rows of `bench_customer` before each update pass) and `bench_blob` (16 arrays of 64 KiB),
and prints the server's reported version, which the report records in `host.servers`. A failed seed fails
every row of that provider and no other. Store types are pinned per provider in the reference model:

| Column | PostgreSQL | MySQL | SQL Server | SQLite |
|---|---|---|---|---|
| `id` | `bigint` | `bigint` | `bigint` | `INTEGER` |
| `name` | `varchar(64)` | `varchar(64)` | `nvarchar(64)` | `TEXT` |
| `email` | `varchar(128)` | `varchar(128)` | `nvarchar(128)` | `TEXT` |
| `country` | `char(2)` | `char(2)` | `nchar(2)` | `TEXT` |
| `is_active` | `boolean` | `tinyint(1)` | `bit` | `INTEGER` |
| `visits` | `integer` | `int` | `int` | `INTEGER` |
| `balance` | `numeric(18,2)` | `decimal(18,2)` | `decimal(18,2)` | `TEXT` |
| `score` | `double precision` | `double` | `float` | `REAL` |
| `created` | `timestamp with time zone` | `datetime(6)` | `datetime2` | `TEXT` |
| `external_id` | `uuid` | `char(36)` | `uniqueidentifier` | `TEXT` |
| `notes` | `varchar(256)` | `varchar(256)` | `nvarchar(256)` | `TEXT` |

**Row checksum.** `RowChecksum` is FNV-1a 64 over every row a timed pass read, in result order, each column in
declared order. Null is `0x00`; a present value is `0x01` and then: `long`, `int` and `bool` as an 8-byte big-endian
`long`; `double` as its IEEE 754 bits big-endian; `decimal` with trailing zeros removed, then a sign byte, a scale byte
and the 96-bit integer big-endian; `string` as a 4-byte big-endian length and its UTF-8; `DateTime` as its `Ticks`,
8 bytes big-endian, `Kind` ignored; `Guid` in big-endian byte order; `byte[]` as a 4-byte big-endian length, then its
bytes mixed as little-endian groups of eight, a rest byte by byte. The reported checksum is the last timed pass's.
Each side also computes the expected checksum from `BenchDataset` in process, untimed, and exits 1 with
`checksum differs from the dataset: expected <x>, got <y>` when a pass differs; an insert row reads `bench_insert`
back ordered by key after each pass and expects the generated batch.

**Warm-up.** `efcore-bench` warms until both the `--warmup` passes and the `--floor` of milliseconds `run.py` gives it
have run, so the JIT reaches steady state. Its result names the floor (`floorMs`) and carries every warm-up pass
(`warmupMs`) with the process's CPU time at the end of each (`warmupCpuMs`). A cold start warms nothing and prints
empty lists. The floor applies only to the reference: the NativeAOT side does not tier. It warms for at least three
passes whatever `--warmup` says (`Rows/DriverRows.cs`), and prints `warmupMs` too. A run whose floor is under today's
(`FLOOR_MS` in `run.py`, 1.5 times the longest any operation took to settle), or whose reference had not settled,
counts for nothing in `met`.

**Cold start.** For `orm.coldstart`, `run.py` launches the child itself under the same `taskset` pinning, in its own
session, with `--warmup 0 --passes 1`: `--warmup` untimed launches, then `--passes` timed ones, each timed from
before `Popen` to reading the line `first-row`. The child prints its JSON result with an empty `passesMs` after that
line; `run.py` fills `passesMs` with its launch times and kills the process group of a launch that passes
`--timeout`. The page cache is warm: the timing covers process start, the model and the first query, not disk reads
of the binaries. Its `allocBytesPerOp` is null.

**Allocations.** `allocBytesPerOp` is the bytes `GC.GetTotalAllocatedBytes(precise: true)` counts inside the timed
passes, divided by the row's units of work, as the median across a side's rounds. The harness's own hashing
allocates nothing.

**Pending rows.** A row with `"managed": "pending"` has no Darkraise side yet: `run.py` leaves it out of the comparison
with `darkraise-bench list`, runs only the native side for every round, and reports `managedMs`, `ratio` and `spread`
null with `pending: true`; the summary prints `pending` beside the reference median. A pending row that `list` prints
is a harness error (`row <id> is pending but darkraise-bench lists it`), and `ledger` accepts those nulls only on
pending rows. Only the SQLite rows are pending today. The ten PostgreSQL rows' first recorded Darkraise side
is ledger run 47618515465 (2026-12-06), every row passing. The reference baseline kept on 2026-11-30 (ledger run 46326536191)
is not stable: 29 of its 36 steady rows miss a 10% spread between rounds or a 5% drift within them (worst 52.4% and
26.9%). The owner accepted it as recorded; compare a later data run against it only with that spread in mind, and see
register row 12 of `docs/dforge/registers/2026-11-29-data-benchmark-rows.md` for the open remedies.

**Network path.** Connections use the port each container publishes on `127.0.0.1`, so the path includes Docker's
userland proxy. The probe found neither the container's bridge address (lower spread at a higher median) nor pinning
the containers off the bench CPU worth building (register row 8 of
`docs/dforge/registers/2026-11-29-data-benchmark-rows.md` holds its figures); `host.servers[].cpuset` is null.

**Selecting rows.** The dispatch input `bench_rows` takes ids and prefixes ending in `*`, comma-separated; empty selects
every row. `run.py --plan` refuses, before anything is published, a selection of data rows whose reference would warm up
for 240 minutes or longer in the first five rounds. At today's floor of 67 s one provider takes 67 minutes and the four
together 268, so a run measures the data rows of one provider at a time. A selection with server rows starts only the
database servers it needs (`run.py --plan` names them) and stops them afterwards:

```bash
gh workflow run ci.yml --ref <branch> -f bench=true -f bench_rows='data.sqlite.*'
gh workflow run ci.yml --ref <branch> -f bench=true -f bench_rows='data.postgres.*,png.decode'
```

The dispatch input `bench_mode` is passed to `run.py` as `--mode`; empty measures, and `settle` runs the reference
alone to find how long it takes to warm up (`-f bench_rows='data.postgres.*' -f bench_mode=settle`). The job may take
300 minutes, and `run.py` starts no round beyond the first five after 240.

Locally, start servers under their own Compose project so the data tests' servers are left alone:
`python3 tools/data/servers.py up --project darkraise-bench --out <scratch>/servers.json`, then
`run.py --rows 'data.sqlite.*,data.postgres.*' --servers <scratch>/servers.json ...`, then `down` with the same
flags.

**Adding the Darkraise side.** Each driver epic takes two steps for each of its rows (spec §3.12): register a runner
in `BenchCommand` that reads the connection file and runs the row's query through `BenchProtocol.TimeAsync`, then
remove the row's `managed` key from `rows.json`. The runner is an `AsyncRowRunner`: it receives the output writer, to
which a cold-start runner writes `first-row`, and returns a `RowResult` whose `AllocBytesPerOp` is the timed passes'
allocations per unit of work (`run.py` refuses a steady data row without one). The Darkraise side may use its own
statement cache, since that is its default; the reference runs the vendor driver as shipped, with no explicit
`PrepareAsync`.

## Remote rows

The `remote.*` rows time the SSH client of the Remote module (`Rows/RemoteRows.cs`, over its public API) against
OpenSSH's own programs. Both are clients of one server in one job, so a ratio says what the client costs, not what the
network does.

| Row | One pass, the same on both sides | Read it for | Bar |
|---|---|---|---|
| `remote.connect-ed25519` | ten times, one after another: connect with the key exchange `curve25519-sha256`, check the host key, log in with an Ed25519 key, run `true`, disconnect | the time to connect, which may be 1.25 times that of `ssh` | 1.25 |
| `remote.connect-mlkem` | the same with `mlkem768x25519-sha256` | the same with the post-quantum key exchange, OpenSSH's and the module's default | none |
| `remote.sftp-download-aes256gcm`, `remote.sftp-upload-aes256gcm` | connect, move the payload of 1 GiB into a new file with the cipher `aes256-gcm@openssh.com`, disconnect | the rate of one large file, which has to reach nine tenths of that of `sftp` | 1.1111 |
| `remote.sftp-download-chacha20`, `remote.sftp-upload-chacha20` | the same with the cipher `chacha20-poly1305@openssh.com` | the same with the cipher that the module puts first on a processor without AES instructions | 1.1111 |
| `remote.keystroke` | 1,000 times, in a terminal opened before the timing: write one byte, read its echo | what a keystroke and its echo cost the client, in time and in allocations | none |
| `remote.channels` | on a connection made before the timing: 32 commands at once, each writing 4 MiB into a file of its own | what the client costs when many channels share one connection | none |
| `remote.rekey-curve25519`, `remote.rekey-mlkem`, `remote.rekey-nistp256` | on a command started before the timing, 128 times: write a line, read 1 MiB. Both sides replace their keys after 1 MiB, with `curve25519-sha256`, `mlkem768x25519-sha256` or `ecdh-sha2-nistp256` | what a key exchange costs by its method | none |

**Keys.** A row with `"ssh": true` in `rows.json` runs against the SSH server; its `corpus` is null, and it has neither
`provider` nor `managed`. Only such a row may have `cpus`, 1 or 2 (§Protocol), which is 2 on the rows of SFTP, and only
such a row that is not gated may have a `bar` that is null: it has no target, the summary prints `-`, and `overBar` is
false.

**The server.** The native `openssh` is `tools/benchmarks/openssh_bench.py`, whose build makes OpenSSH from the tarball
that `tools/remote/compose.yml` pins for `openssh-10.6`, checked against its SHA-256. `run.py` has it start `sshd`
before the first remote row (`serve`) and stop it when the rows are done, also after a failure or an interruption
(`stop`); a server that does not start fails the remote rows and no other. Before each later row it looks whether the
server still runs (`check`): once it has ended, every remote row that is left says so, with the server's last lines.
It listens on `127.0.0.1` as the runner's
user, with two fresh Ed25519 keys and everything it reads and writes in a folder of `/dev/shm`. It runs on the CPUs
below the two highest of the affinity mask, so that it shares none with a side; the report names them with the server's
version and address in `host.servers`. Both sides take one input, `ssh-connection.json` (mode 0600): `host`, `port`,
`user`, `keyFile`, `knownHosts`, `payload` (a file of 1 GiB of random bytes, for a row that moves data), `payloadSha256`,
`scratch` (the folder for the files of a pass) and `library`.

**What both sides force.** The host key `ssh-ed25519` checked against that one known_hosts file, a login with that one
key, read from its file at each connect, and one algorithm of each kind: where a row's options name no other, the key
exchange `curve25519-sha256` and the cipher `aes256-gcm@openssh.com`. No keep-alive runs. The reference reports its
options as `nativeSettings`.

**What is compared.** A side takes its checksum after the timing over what its last timed pass left. On a connect row
that is the names of the key exchange, the host key and the two ciphers that the last connection negotiated, so that a
side which took another algorithm fails the row. On a row of SFTP it is the file that arrived, which has to be the
payload as well; on `remote.keystroke` the echoes, on `remote.channels` the 32 files in the order of their commands, and
on a `remote.rekey-*` row the last MiB. The managed side holds the last two against the payload itself. A command that ends with another status than 0, an output that is longer or
shorter than it has to be and an echo of another byte fail the row too.

**The files of a pass** stand in `scratch`, in memory, under names that begin with the side (`managed-`, `native-`).
Every pass writes new ones. Those of the pass before are deleted before it, outside the timing, and the last ones before
the process ends, because two sides in five rounds would fill the memory.

**The terminal of `remote.keystroke`** runs `stty -icanon; echo ready; exec head -c <n> >/dev/null`, where n is every
byte that the process will send, those of the warm-up included. The echo is the kernel's. Without `-icanon` a line would
end at 4,096 bytes, and because a terminal passes no end of input on, the command has to end by itself. The reference
runs with `ObscureKeystrokeTiming=no`: `ssh` otherwise sends keystrokes on a clock of 20 ms, which the row would time.

**The key exchanges of the `remote.rekey-*` rows** come from `RekeyAfterBytes = 1048576` on the one side and
`RekeyLimit=1M` on the other. A turn of 1 MiB passes the limit once with its framing, so the exchange lies between two
turns. Each side then makes one more pass, untimed and on a connection of its own, and counts the exchanges in its log:
a side that made fewer than its turns fails the row, which would have timed plain data.

**Reading the numbers.**

- The reference's times hold the start of its programs under `timeout`: one `ssh` for every connection, one `sftp`,
  which starts an `ssh`, for every transfer, and 32 `ssh` for every pass of `remote.channels`, which share the
  connection of a master. On `remote.keystroke` and the `remote.rekey-*` rows the one `ssh` runs before the timing
  begins. The managed side is one process for all of its passes, as in an application.
- The module transfers with its defaults: the file is written under another name beside its target and renamed at the
  end, a few round trips that `sftp`, which writes the target itself, does not have.
- What the server does in a connect counts on both sides alike.
- A pass of an SFTP row begins with a connect, in which the module is faster by the start of `ssh`. That hides a slower
  transfer, so the summary has `(managed - c_m) / (native - c_n)` beside the ratio, where `c` is a tenth of the median of
  `remote.connect-ed25519` in the same run: select that row with those of SFTP, or there is no such number. A row that is
  over its bar by either of the two is `missed`.
- `sshd` does the same work for both sides and is often the limit of both, so that a ratio near 1 says little about what
  the client spends. `cpuSecondsPerPass` says it: the median over the rounds of the CPU time of a pass, the timed ones on
  the managed side; on the reference's all of them, because the time of a program that serves every pass, with its login,
  is known only when it has ended.
- `mibPerSecond` is what a pass moves by the median time of a pass, the connect of an SFTP row included.
- A spread that has the bar inside says nothing yet: the summary asks for one more dispatch, and both are reported.
- `allocBytesPerOp` is `{"managed": <bytes>, "native": null}`: per connection on the connect rows, per 32 KiB of data,
  the most that one packet carries, on those of SFTP and on `remote.channels`, per round trip on `remote.keystroke` and
  per turn on the `remote.rekey-*` rows. On those of SFTP the connect is in it. The reference is another program, in which there is nothing to count.
- The `remote.rekey-*` rows are read one against another. What the data of a turn costs is the same in all three, so the
  difference between two rows, divided by 128, is the difference between two methods, client and server together. In a
  connect it would vanish.
- The load warning (§Protocol) counts the server too, so it says nothing on these rows.
- On `remote.keystroke` the reference is a loop of Python that writes into a pipe of `ssh` and reads from another, all of
  it on the one CPU: part of its time is none of `ssh`'s.
- With AES-GCM the module replaces its keys once in each GiB, by its default limit, and `ssh` does not. With ChaCha20
  both do.
- The module's kernels are those of 256 bits here, as in every row. An application published with NativeAOT's default
  instruction set has the 128-bit ones, which `bench_build=default` measures.

The managed side of each row also runs in a test, small and against the scripted server (`RemoteRowsRunTests`).

Run these rows by themselves: the four of SFTP alone move 240 GiB, and the bench job has 45 minutes for everything.

```bash
gh workflow run ci.yml --ref <branch> -f bench=true -f bench_rows='remote.*'
gh workflow run ci.yml --ref <branch> -f bench=true -f bench_build=default -f bench_rows='remote.connect-ed25519,remote.sftp-download-chacha20,remote.sftp-upload-chacha20'
```
