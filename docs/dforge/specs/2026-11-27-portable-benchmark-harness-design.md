# Portable benchmark harness — design

**Written 2026-11-27.** M1 epic #4 of the portable media stack
(`docs/dforge/specs/2026-11-24-portable-media-stack-design.md`, R10). darkraise-framework at `3c5b4854`.

**Execution strategy:** sequential — inline execution; one plan on `feat/portable-benchmark-harness`, each task
verified by a push.

**Depth:** full — new-subsystem

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-11-27).

1. **Process.** "Full dforge flow (Recommended)".
2. **Where the harness measures**, given that R4 names "the reference machine" and nothing defines one. Asked: the
   ghr pool with a ratio per job, one pinned pool host, or the owner's workstation by hand. Answer: **"ghr pool, ratio
   per job (Recommended)"**: managed and native run back to back in one job on whichever pool host takes it; the
   recorded result is the managed/native ratio plus that host's fingerprint.
3. **M1's sample rows.** Asked: PNG decode and encode, PNG decode only, or PNG and BMP decode. Answer: **"PNG decode +
   encode (Recommended)"**: two rows against libpng, encode at a matched zlib level and filter strategy.
4. **The benchmark inputs.** Asked: a public photo set in LFS, images generated at run time, or both. Answer:
   **"Public photo set in LFS (Recommended)"**: a pinned public set, fetched by SHA-256 and stored in LFS as its own
   register asset.
5. **When it runs and whether it gates.** Asked: dispatch and record only, dispatch and gate at 2x now, or every push
   and record only. Answer: **"Dispatch, record only (Recommended)"**: a new `ci.yml` dispatch input; the job fails
   only when the harness itself breaks; each row carries a `gated` flag, off for now, that a codec epic or M13 turns
   on.
6. **Approach.** Asked: a new portable harness, generalising `tests/Darkraise.Imaging.Benchmarks`, or xUnit timing
   tests (the do-less option). Answer: **"New portable harness (Recommended)"**: a new `net10.0` project published
   with NativeAOT for linux-x64, a C tool timing libpng on the same in-memory bytes with the same protocol, and a
   Python step merging both; the Windows editor harness and darkfoto stay untouched.

Design choices made without a question, for the critic and Fable to check:

- **The corpus is the Kodak suite as distributed**: 24 PNG files, 8-bit RGB, not interlaced. Two rows only, as
  Decision 3 says; 16-bit and interlaced rows are M2's PNG epic's (R17), added through §3.3.
- **Both sides are handed the same file paths on the command line** by the orchestrator; neither resolves assets
  itself. The managed harness therefore does not reference `Darkraise.Imaging.Testing` (`VerificationAssets` walks up
  from the executable, which a published binary under `$RUNNER_TEMP` cannot do).
- **"Same work" is checked, not assumed**: each side computes a checksum of what it decoded, outside the timed passes,
  and the orchestrator refuses a row whose sides disagree (§3.6).
- **Interleaved rounds**: the orchestrator alternates managed and native processes round by round, so drift on a
  shared host (another job, thermal state) lands on both sides.
- **A bench dispatch runs only the bench job**, not the portable suite, so the suite's CPU load never shares a
  measurement window with it.
- **Default NativeAOT instruction set**: the harness publishes with the SDK's default `IlcInstructionSet`, which is
  what a NuGet consumer's AOT app gets; the report records what the binary sees (`Vector128` and `Vector256`
  `IsHardwareAccelerated`).
- **The report artifact is kept 90 days**, the longest the workflow sets, since it is the only record of a baseline;
  no result is committed to the repository.

## 1. Goal and scope

R10: a portable (`net10.0`) benchmark harness runs every R4 row and records the native baseline beside it. R4: each
codec's decode and encode, PDF page render and OCR page time, measured on the NativeAOT build, is at most 2x the
native reference for the same work. M1's exit for this epic (programme spec §9): the benchmark harness runs one sample
target.

In scope:

- A new project `tests/Darkraise.Benchmarks` (`net10.0`, `PublishAot`, executable `darkraise-bench`) holding the
  managed side of each row.
- A row table, `tests/Darkraise.Benchmarks/rows.json`, naming each row's operation, corpus, native tool and bar.
- `tools/benchmarks/png_bench.c`, libpng's side of the PNG rows, compiled on the runner.
- `tools/benchmarks/run.py`, the orchestrator: it compiles the native tool, runs both sides in interleaved rounds,
  checks they did the same work, and writes the JSON report and the job summary table.
- The Kodak suite under `tests/assets/verification/benchmark/png/` in LFS, as register asset `benchmark.png`.
- A `bench` dispatch input on `ci.yml` and a `bench` job on the ghr pool; the push-triggered portable job also builds
  the harness so it cannot rot between dispatches.
- The docs that tell a codec epic how to add a row.

Out of scope: turning any row's gate on (Decision 5: a codec epic or M13's "Performance budget met" does); making the
PNG codec faster; rows for formats other than PNG; the Windows editor harness (`tests/Darkraise.Imaging.Benchmarks`,
`tools/bench-imaging.sh`), which stays as it is; arm64, Windows and macOS measurements (the pool is linux-x64; R58's
platform matrix is M1 epic #8).

## 2. Where it stands (checked 2026-11-27)

- `tests/Darkraise.Imaging.Benchmarks` is `net10.0-windows`, references `Darkraise.Win32UI` and
  `Darkraise.Imaging.Testing`, and holds 22 editor rows (`targets/imaging-benchmarks.json`) with absolute targets
  gated only on a CPU matching `Ryzen 7 5800X|Core.* i7-12700`. darkfoto's `dfverify` consumes it. It has no native
  baseline and does not build off Windows.
- `PngCodec.Encode` (`src/Darkraise/Imaging/Codecs/Png/PngCodec.cs:150-197`) always writes colour type 6 (RGBA) at 8 or
  16 bits, through `ZLibStream` at `CompressionLevel.Optimal`, which the runtime passes to zlib as
  `Z_DEFAULT_COMPRESSION` (dotnet/runtime `release/10.0`, `DeflateStream.cs:128`, read 2026-11-27), choosing each row's filter with libpng's heuristic: the
  smallest sum of residuals read as signed bytes over all five filters (`PngFilters.FilterBest`). It writes no
  ancillary chunks. `PngEncoderOptions` has no settings.
- The PNG codec inflates and deflates through `System.IO.Compression`, whose zlib is the runtime's bundled native
  zlib-ng. The PNG rows therefore compare, for their zlib share, the runtime's zlib-ng with the host's zlib; a later
  managed inflate (R12 lists none) would change that share. Recorded as context, not changed here.
- `CodecRegistry.DecodeToBuffer(source, target: null)` decodes to the codec's native format;
  `CodecRegistry.Encode("png", frames, stream, options)` encodes (`src/Darkraise/Imaging/Codecs/CodecRegistry.cs:128-215`).
- The pool hosts run Debian 13 (trixie) with `cc (Debian 14.2.0-19) 14.2.0` and libpng 1.6.48 (the conformance
  manifest's `reference` block, `tests/assets/verification/conformance/png/manifest.json`). Whether clang and zlib's
  headers, which NativeAOT's Linux linker step needs, are installed is unknown, and so is whether a job can `sudo`
  (`tools/ci-tool-check.sh` installs only when `sudo -n true` succeeds).
- Kodak suite: `https://r0k.us/graphics/kodak/kodak/kodimNN.png`, NN 01-24, fetched 2026-11-27: 24 files,
  15,394,305 bytes, each 8-bit RGB (colour type 2), not interlaced, 768x512 (kodim04, 09, 10, 17, 18, 19 are
  512x768); the SHA-256 pins are in the Appendix. The index page that states the licence answered 401 and 403 to
  scripted requests on 2026-11-27; the release is widely cited as "released by the Eastman Kodak Company for
  unrestricted usage" (A15 asks the owner to confirm it).
- `tools/lfs-include.py` selects LFS globs by gate only; `register.json` gates are `commit`, `nightly`, `milestone`.
- The ghr pool shows timing flakes in wall-clock tests (conformance register row #4, ci-on-ghr rows #7 and #8).

## 3. Design

### 3.1 Layout

```
tests/Darkraise.Benchmarks/
  Darkraise.Benchmarks.csproj     net10.0, Exe, PublishAot, AssemblyName darkraise-bench, references src/Darkraise only
  Program.cs                      `list` and `run`
  BenchProtocol.cs                warm-up, timed passes, JSON line
  Checksum.cs                     FNV-1a 64 over canonical RGBA8 rows
  Rows/PngDecodeRow.cs
  Rows/PngEncodeRow.cs
  rows.json                       the row table (§3.3)
  README.md                       how to add a row
tools/benchmarks/
  png_bench.c                     libpng's side (§3.5)
  run.py                          the orchestrator (§3.7)
tests/assets/verification/benchmark/png/
  source.json                     origin, licence, per-file URL, size, SHA-256 (git)
  images/kodimNN.png              the suite, unchanged (LFS)
```

The project joins `Darkraise Framework.slnx`. `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended` apply, as
in the other test-support projects, and `IsAotCompatible` is set, so the analyzers report trim and AOT problems on a
plain build.

### 3.2 Corpus

`.gitattributes` puts `tests/assets/verification/benchmark/*/images/**` in LFS and keeps `source.json` as text.
`register.json` gains `benchmark.png`: kind `corpus`, storage `lfs`, gate `milestone`, path glob
`benchmark/png/**`, requirement ids `R4` and `R10`, `owningDoc` `tests/Darkraise.Benchmarks/README.md`, provenance
"Kodak Lossless True Color Image Suite, via r0k.us". The `milestone` gate keeps it out of every push's LFS fetch;
`corpus=true` dispatches fetch it with `--all`, and nothing there reads it. `source.json`:

```json
{ "schemaVersion": 1, "origin": "Kodak Lossless True Color Image Suite", "licence": "<owner-confirmed wording>",
  "files": [ { "name": "kodim01.png", "url": "https://r0k.us/graphics/kodak/kodak/kodim01.png",
               "size": 736501, "sha256": "a56e27cb…" } ] }
```

Values in `<…>` and `…` are illustrative here and in the JSON below; the Appendix holds the real pins.

The session fetches the files once, checks every pin, and commits them through LFS on this dev host (git-lfs is
installed here; conformance Decision 4). The pool never contacts r0k.us. `THIRD-PARTY-NOTICES.md` gains the suite's
notice.

### 3.3 Row table

```json
{ "schemaVersion": 1,
  "rows": [
    { "id": "png.decode", "corpus": "benchmark.png", "native": "png", "operation": "decode", "bar": 2.0, "gated": false },
    { "id": "png.encode", "corpus": "benchmark.png", "native": "png", "operation": "encode", "bar": 2.0, "gated": false }
  ] }
```

`corpus` is a register asset id; the orchestrator passes every file under its path glob that matches `images/*`,
sorted by name. `native` keys `run.py`'s tool table (`{"png": {"source": "png_bench.c", "pkg_config": "libpng",
"apt": "libpng-dev"}}`); `operation` is the tool's first argument. `bar` is R4's ratio. `gated` false means a row over
its bar is reported, never failed. A row's id is also its managed implementation's id: `darkraise-bench list` prints
the ids it implements, and the orchestrator refuses a table row the executable does not list, and an executable row the
table does not hold.

### 3.4 Managed side

`darkraise-bench list` prints one row id per line. `darkraise-bench run <row> --warmup <w> --passes <p> <file>...`
reads every file into memory, then runs the protocol (§3.6) and prints one JSON object on stdout:

```json
{ "row": "png.decode", "side": "managed", "passesMs": [41.2, 40.9, 41.0, 41.3, 40.8], "checksum": "9f3c…",
  "bytesOut": null, "runtime": ".NET 10.0.<n>", "aot": true, "simd": { "vector128": true, "vector256": true } }
```

- `png.decode`: each pass decodes every input through `CodecRegistry.DecodeToBuffer` with `target: null` (native
  format, RGB 8-bit for this corpus) and disposes the buffer.
- `png.encode`: before timing, each input is decoded once to RGBA 8-bit; each pass encodes every buffer with
  `CodecRegistry.Encode("png", …, new PngEncoderOptions())` into one reused `MemoryStream` (length reset per image).
  `bytesOut` is the encoded size of the last pass, summed over the inputs.
- `aot` is `!RuntimeFeature.IsDynamicCodeSupported`, true only in a NativeAOT build.
- A failure (an unreadable file, a codec exception) prints the message on stderr and exits 1; an unknown row or option
  exits 2.

### 3.5 Native side

`png_bench <decode|encode> --warmup <w> --passes <p> <file>...` does the same work with libpng's classic API and prints
the same JSON object with `"side": "native"`, plus `"library": "libpng <png_get_libpng_ver>"` and
`"zlib": "<zlibVersion()>"`.

- `decode`: `png_set_read_fn` over the in-memory file, no transforms (RGB 8-bit stays RGB 8-bit), rows into a buffer
  allocated per image and freed after it.
- `encode`: input decoded once to RGBA 8-bit before timing (`png_set_add_alpha(0xFF, PNG_FILLER_AFTER)`); each pass
  writes colour type 6, bit depth 8, no interlace, `png_set_compression_level(…, Z_DEFAULT_COMPRESSION)`,
  `png_set_filter(…, 0, PNG_ALL_FILTERS)`, and no ancillary chunk, through `png_set_write_fn` into one growable
  buffer reused across passes. This is the same work as `PngCodec.Encode`: same colour type, depth and filter
  heuristic, and the same zlib level request (§2); each zlib maps that request to level 6.
- A libpng error prints the message on stderr and exits 1; bad arguments exit 2.

`run.py` compiles it with `cc -O2 -o <tmp>/png_bench png_bench.c $(pkg-config --cflags --libs libpng)` (zlib comes
with libpng's link line). No project references libpng, and no C# file imports it.

### 3.6 Protocol and the same-work check

Both sides, per process: read all inputs, run `w` untimed warm-up passes, then `p` timed passes, each timed with a
monotonic clock (`Stopwatch.GetTimestamp`; `clock_gettime(CLOCK_MONOTONIC)`). Then, untimed, the checksum: FNV-1a 64
over the canonical RGBA 8-bit rows (no stride padding) of every input in order.

- For `decode`, the checksum is over the side's own decode of each input converted to RGBA 8-bit.
- For `encode`, it is over the side's own decode of each of its encoded outputs from the last pass, so a valid
  encoding of the same pixels gives the decode checksum.

The orchestrator requires, per row, the managed and native checksums equal, and for `encode` both equal to the decode
checksum of the same corpus when both rows ran. A mismatch fails the run: a row whose sides decoded different pixels
measured different work.

Defaults: `w = 1`, `p = 5`, 5 rounds per row. A round runs the managed process, then the native one; rounds repeat
that order. Each process has a 300-second timeout.

### 3.7 Orchestrator and report

`run.py --managed <darkraise-bench> --out <report.json> [--summary <file>] [--rows <id>,…] [--rounds n] [--passes p]
[--warmup w]`, and `run.py --tools`, which prints the tool-check line
(`cc=gcc pkg-config=pkg-config pkg:libpng=libpng-dev clang pkg:zlib=zlib1g-dev python3 git-lfs`).

Per row: `managedMs` and `nativeMs` are the medians of all timed passes of that side across its rounds; `ratio` is
`managedMs / nativeMs`; a round's ratio is the median of that round's managed passes over the median of the same
round's native passes, and `spread` is the smallest and largest round ratio. The report:

```json
{ "schemaVersion": 1, "commit": "<sha>", "runId": "<GITHUB_RUN_ID or local>", "startedUtc": "<ISO 8601>",
  "host": { "hostname": "", "cpu": "<model name>", "logicalCpus": 0, "memTotalKb": 0, "kernel": "", "os": "",
            "loadavgBefore": "", "loadavgAfter": "" },
  "toolchain": { "cc": "", "library": "libpng 1.6.48", "zlib": "", "runtime": "", "aot": true,
                 "simd": { "vector128": true, "vector256": true } },
  "protocol": { "rounds": 5, "passes": 5, "warmup": 1 },
  "rows": [ { "id": "png.decode", "managedMs": 0, "nativeMs": 0, "ratio": 0, "spread": [0, 0], "bar": 2.0,
              "gated": false, "overBar": false, "bytesOut": { "managed": null, "native": null },
              "checksum": "", "passesMs": { "managed": [], "native": [] } } ] }
```

`--summary` appends a Markdown table (row, managed ms, native ms, ratio, spread, bar, gated, host CPU) to the file,
which the job points at `$GITHUB_STEP_SUMMARY`. Exit codes: 0 when every row ran and agreed and no gated row is over
its bar; 1 on a harness failure (§4) or a gated row over its bar; 2 on bad arguments. The report is written in both
the 0 and the gated-over-bar case; on a harness failure it is written with the failing row's `error` and no ratio.

### 3.8 CI

- `ci.yml` gains the input `bench` (boolean, default false) and `${{ inputs.bench }}` in its concurrency group.
- Job `bench`: `if: github.event_name == 'workflow_dispatch' && inputs.bench`, `runs-on: [self-hosted, homelab,
  darkraise-linux]`, `timeout-minutes: 45`. Steps: checkout (`lfs: false`); `tools/ci-host-check.sh`; tool check
  with `run.py --tools`; LFS pull of `benchmark.png` only, into the host cache, through
  `tools/lfs-include.py --asset benchmark.png` (a new option: the globs of the named assets); `setup-dotnet`;
  `dotnet publish tests/Darkraise.Benchmarks/Darkraise.Benchmarks.csproj -c Release -r linux-x64 -o
  "$RUNNER_TEMP/bench"`; `run.py` with `--summary "$GITHUB_STEP_SUMMARY"`; upload artifact `bench-report` (the report
  JSON, `retention-days: 90`, `if: always()`); `dotnet build-server shutdown`.
- The `portable` job's `if` in `ci.yml` also excludes a dispatch with `bench` set; the `linux` job of
  `portable-tests.yml` gains a step that builds `tests/Darkraise.Benchmarks` in Release (a JIT build), so every push,
  and `publish.yml` through the same workflow, compiles it.

### 3.9 Docs

`tests/Darkraise.Benchmarks/README.md`: the protocol, the same-work check, the report fields, how to dispatch, and
the steps to add a row (managed row class, native tool or operation, `rows.json` entry, corpus asset with pins).
`CLAUDE.md`: the `bench` input in the CI paragraph, and `Darkraise.Benchmarks` in Tests & Samples beside, and
distinguished from, `Darkraise.Imaging.Benchmarks`.

## 4. Error handling

Harness failures, each exit 1 from `run.py` naming the row, the side and the cause: a process exits non-zero, times out,
or prints anything but one JSON object; a row in `rows.json` that `darkraise-bench list` does not print, or the
reverse; a managed result with `aot: false` ("not a NativeAOT build"); `passesMs` not holding exactly `p` positive
values; a checksum disagreement (§3.6); an input missing or still an LFS pointer (checked by size against
`source.json` before any process starts); the native tool failing to compile. A ratio over the bar on an ungated row
is not a failure: the row is marked `overBar` and the summary says "over 2.0x (not gated)".

## 5. Testing

- `tools/tests/test_bench_run.py` drives `run.py` with stub `darkraise-bench` and `png_bench` executables (Python
  scripts printing canned JSON, recording their call order in a file): medians, ratio and spread; round order; every
  §4 failure; gating; the report fields and the summary table; `--tools`.
- `tools/tests/test_workflows.py`: the `bench` job's trigger, runner labels, artifact and retention; the portable
  job skipped on a bench dispatch and building the harness on a push.
- `tools/tests/test_lfs_include.py`: `--asset`.
- `tools/tests/test_benchmark_corpus.py`: every file under `benchmark/png/images` matches its `source.json` size and
  SHA-256 when fetched (and is an LFS pointer naming that SHA-256 when not), no file is unpinned, and
  `git check-attr filter` reports `lfs` for the images and not for `source.json`.
- `tests/Darkraise.Tests/Benchmarks/BenchRowsTests.cs` (portable suite) runs `PngDecodeRow` and `PngEncodeRow` over two
  small generated PNGs: `p` positive pass times, the decode checksum equal to FNV-1a 64 of the registry's RGBA 8-bit
  decode, and the encode checksum equal to the decode checksum. The test project references the harness project.
- The native tool runs only in the bench job; the dispatch (A2) is its test.

## Acceptance

A1. [test, high] `rows.json` holds exactly `png.decode` and `png.encode`, each with corpus `benchmark.png`, native `png`, bar 2.0 and `gated` false, and `run.py` refuses a table whose rows differ from what `darkraise-bench list` prints, naming the extra or missing id.
A2. [demo, high] `ci.yml` dispatched on the feature branch with `bench=true` and no other input runs only the `bench` job, on the pool; it publishes `darkraise-bench` with NativeAOT, runs both rows for 5 interleaved rounds of 5 timed passes per side, writes a summary table with managed ms, native ms, ratio, spread, bar and host CPU, uploads `bench-report` kept 90 days, and succeeds whatever the ratios.
A3. [test, neg, high] `run.py` exits 1 naming the row and both checksums when the managed and native checksums of a row differ, or an encode checksum differs from the decode checksum, and reports no ratio for that row.
A4. [test, neg, high] `run.py` exits 1 with "not a NativeAOT build" when the managed side reports `aot: false`.
A5. [test, high] A gated row over its bar makes `run.py` exit 1 with the report written; an ungated row over its bar exits 0 and the summary marks it "over 2.0x (not gated)".
A6. [test, high] `managedMs` and `nativeMs` are the medians of all timed passes per side, `ratio` is their quotient, `spread` is the smallest and largest per-round ratio, and the processes run managed, native, managed, native… for the round count asked.
A7. [test, neg, high] `run.py` exits 1 naming the row and side when a process exits non-zero, passes its timeout, prints anything but one JSON object, or returns other than `p` positive pass times; and before starting any process when an input is missing or is still an LFS pointer.
A8. [test, high] The report holds `schemaVersion`, `commit`, `runId`, `startedUtc`, the `host` block (hostname, CPU model, logical CPUs, memory, kernel, OS, load average before and after), the `toolchain` block (cc, libpng, zlib, runtime, `aot`, `simd`), the `protocol` block, and per row the fields of §3.7.
A9. [test, high] `BenchRowsTests`: over two generated PNGs, `PngDecodeRow` returns `p` positive pass times and the checksum of the registry's RGBA 8-bit decode, and `PngEncodeRow` returns a checksum equal to that decode checksum.
A10. [test, neg, high] The workflow tests assert that the `bench` job runs only from a dispatch with `bench` true, only on `[self-hosted, homelab, darkraise-linux]`, uploads `bench-report` with `retention-days: 90` even on failure; that a bench dispatch skips the portable job; and that a push still runs the portable suite with its Timing and Corpus exclusions unchanged.
A11. [test, high] The push-triggered portable job builds `tests/Darkraise.Benchmarks` in Release, so a change that breaks the harness fails a push.
A12. [test, neg, high] `test_benchmark_corpus.py`: every `benchmark/png/images` file matches its `source.json` size and SHA-256 or is an LFS pointer naming it, no file there is unpinned, the images are LFS-tracked and `source.json` is not.
A13. [test, high] `tools/lfs-include.py --asset benchmark.png` prints `tests/assets/verification/benchmark/png/**`; an unknown asset id exits non-zero naming it.
A14. [demo, neg, high] `git diff master -- tests/Darkraise.Imaging.Benchmarks tools/bench-imaging.sh` is empty at the end of the plan, no `*.csproj` or `*.props` names libpng (conformance A17's test still passes), and `darkraise-bench` references only `src/Darkraise`.
A15. [demo, medium] `tests/Darkraise.Benchmarks/README.md` gives the steps to add a row; `CLAUDE.md` names the `bench` input and the harness; `THIRD-PARTY-NOTICES.md` and `source.json` carry the Kodak suite's notice as "released by the Eastman Kodak Company for unrestricted usage". Q: Is that wording, which could not be re-read from r0k.us on 2026-11-27, acceptable as the suite's licence for the public repository's LFS?
A16. [demo, medium] Two `bench=true` dispatches of the same commit that land on the same pool host report each row's ratio within 15% of each other. Q: Should the spec hold the harness to a 15% repeatability bar on the pool, or only record the spread without a bar?

## Riskiest assumption

That `dotnet publish -r linux-x64` with `PublishAot` works on the pool hosts: NativeAOT's Linux link step needs clang
(or a configured gcc) and zlib's development files, and whether the hosts have them, or let a job install them through
`sudo`, is unknown (§2). Evidence: none yet — unverified — the plan's first task verifies it, with a probe dispatch
that publishes a minimal `darkraise-bench` with NativeAOT on the pool and runs `list`. If the tools are missing and the
job cannot install them, the session stops and asks the owner to install them on the hosts once.

## Appendix: Kodak pins (fetched 2026-11-27)

| File | Bytes | SHA-256 |
|---|---|---|
| kodim01.png | 736501 | a56e27cbf5f843c048b6af1d6e090760e9c92fadba88b7dee0205918a37523bd |
| kodim02.png | 617995 | 4f4b74a79237e311d72cad958237b5f7088d8bce1c82305ebefe1a70e3022dfd |
| kodim03.png | 502888 | e25ca1ff2f0c0cb5fdfd5f9b0a0bb21ac4c3de3c84a67f35b09a85d3306249db |
| kodim04.png | 637432 | e3b946107c5d3441c022f678d0c3caf1e224d81b1604ba840a4f88e562de61aa |
| kodim05.png | 785610 | 10349e963c5c813d327852f82c1795fa4148d69fedffc4c589bee458e3ac3d53 |
| kodim06.png | 618959 | 363510303b715d4cbc384e1ce227e466b613a09e1b71ae985882bf8e7fbd9b18 |
| kodim07.png | 566322 | b77d3f006f42414bb242222e0482e750c0fb9e5ee8d4bed2f6f11c5605fe54a4 |
| kodim08.png | 788470 | ba23983c76b4832ee0e8af0592664756841a16779acd69f792e268fb6d13d6e7 |
| kodim09.png | 582899 | 6a4361c2fc194feb4edaa9f9a4a0620fb9943e460ac7fdf037fb0f6dd6607a7d |
| kodim10.png | 593463 | 9dfb70f5867c29ff9ed6313683f19b3d867849e40fbc0c4c54a4a89df341cf23 |
| kodim11.png | 621023 | 7936814b58b5387fce2e4e2488b4ec830dadd95fa9520f358ddb30990b50f2b6 |
| kodim12.png | 531024 | d78c37c2f04f23761ed2367dd77e2db584ddd4c3950833fecf89f199a8126980 |
| kodim13.png | 822712 | bc34a3ce58dea09dce1704c997171602de90cb34d0c8503a988b77f473d39b08 |
| kodim14.png | 692201 | 55a94550ff18f3246c4074fd32b77b0c74447c26b6ad274d564d999c0450ba6e |
| kodim15.png | 612582 | 7538cbb80cb9103606c48b806eae57d56c885c7f90b9b3be70a41160f9cbb683 |
| kodim16.png | 534247 | a89c7268ccd4718ba424a99fc4643c572cf692ca6eae887185ceb4e9f11d2e54 |
| kodim17.png | 602078 | 37afcc89fbdcb76d9518e04b2fc011027e2f4cd14b3b2f83cefd721641a47c5b |
| kodim18.png | 780947 | 1a9258c365988961d87a0598725b609139c303ad48a5aad6c503c3b1a87849aa |
| kodim19.png | 671476 | b7450b264b1b0a411390d8931b112c27905a992520fc90569dc4b920aa32bbdc |
| kodim20.png | 492462 | 3b46c71e3b92a563820ba32936be8330c586c41f938efd94be938386aae4328a |
| kodim21.png | 637051 | ac958597c82073f6bb65129c68f72b651db5b9efd82e11547d07350214bc268b |
| kodim22.png | 701970 | 1cee58eb1f2d9c7ebb254d208a03c783ce6cf2c4d8c2cf45e235dd23b4ce1b29 |
| kodim23.png | 557596 | e3111a2fd4da24af15d6459ef9eacfe54106b38e27b4a21821b75c3f5d2d5baf |
| kodim24.png | 706397 | 1071c68372cc5a01435c2c225a5cf7d4bb803846ec08bb6b3d6721b156d7cb96 |
