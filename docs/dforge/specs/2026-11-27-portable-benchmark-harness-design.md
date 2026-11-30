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
7. **A15 at the spec review: the Kodak licence wording.** Asked: confirm in a browser, accept the cited wording, or
   use another photo set. Answer: **"Accept the cited wording"**: `source.json` and `THIRD-PARTY-NOTICES.md` use
   "released by the Eastman Kodak Company for unrestricted usage", and `source.json` records that it comes from
   secondary citation.
8. **Do the two pool hosts share physical hardware?** Answer: **"Separate machines"**.
9. **A19 (Fable ruling 20).** Answer: **"Keep, defer if billing fails (Recommended)"**: the plan attempts the
   Windows and macOS dispatch at the end; if hosted runners still refuse to start, A19 becomes a deferred register
   row tied to codec register row #3 and the branch still finishes.
10. **Approval.** Answer: **"Approve and run unattended"** (2026-11-27).

Early CI: none

Finish: merge

Worktree: worktree

Design choices made without a question, for the critic and Fable to check:

- **The corpus is the Kodak suite as distributed**: 24 PNG files, 8-bit RGB, not interlaced. Two rows only, as
  Decision 3 says; 16-bit and interlaced rows are M2's PNG epic's (R17), added through §3.3.
- **Both sides are handed the same file paths on the command line** by the orchestrator; neither resolves assets
  itself. The managed harness therefore does not reference `Darkraise.Imaging.Testing` (`VerificationAssets` walks up
  from the executable, which a published binary under `$RUNNER_TEMP` cannot do).
- **"Same work" is checked, not assumed**: each side computes a checksum of what it decoded, outside the timed passes,
  and the orchestrator refuses a row whose sides disagree (§3.6).
- **Interleaved, pinned rounds**: the orchestrator alternates managed and native processes, swapping which goes first
  each round, and runs both on the same logical CPU, so drift on a shared host (another job, thermal state, a slower
  core) lands on both sides.
- **A bench dispatch runs only the bench job**, not the portable suite, so this run's own suite never shares a
  measurement window with it; combining `bench` with another input is refused rather than silently dropping it.
- **Default NativeAOT instruction set**: the harness publishes with the SDK's default `IlcInstructionSet`, which is
  what a NuGet consumer's AOT app gets; the report and summary show what the binary sees (`Vector128` and `Vector256`
  `IsHardwareAccelerated`).
  Superseded 2026-11-28: from the shared codec primitives epic on, R4 rows measure x86-64-v3 (that spec's
  Decision 7); the harness publishes for `linux-x64` and `win-x64` with `IlcInstructionSet` `x86-64-v3`, and `run.py`
  refuses an x64 host whose `/proc/cpuinfo` lacks one of its flags.
- **Results are kept twice**: the report artifact for 90 days (the longest the workflow sets), and one line per kept
  dispatch in a committed ledger, `tests/Darkraise.Benchmarks/results.jsonl`, so a baseline outlives the artifact
  until M13 (critic finding; Fable ruling 3).
- **The row table, not the orchestrator, says what "same work" means**: each row names a comparison mode and the
  options both sides receive, and each native tool carries its own build recipe, so a lossy codec, a PDF renderer or
  OCR adds a mode or a recipe instead of redesigning the harness (critic finding). Only `exact` is implemented in M1.

## 1. Goal and scope

R10: a portable (`net10.0`) benchmark harness runs every R4 row and records the native baseline beside it. R4: each
codec's decode and encode, PDF page render and OCR page time, measured on the NativeAOT build, is at most 2x the
native reference for the same work. M1's exit for this epic (programme spec §9): the benchmark harness runs one sample
target.

In scope:

- A new project `tests/Darkraise.Benchmarks` (`net10.0`, `PublishAot`, executable `darkraise-bench`) holding the
  managed side of each row.
- A row table, `tests/Darkraise.Benchmarks/rows.json`, naming each row's operation, corpus, comparison mode, options,
  native tool and bar, and each native tool's build recipe.
- `tools/benchmarks/png_bench.c`, libpng's side of the PNG rows, compiled on the runner.
- `tools/benchmarks/run.py`, the orchestrator: it builds the native tool, runs both sides in interleaved, pinned
  rounds, checks they did the same work, writes the JSON report and the job summary table, and appends ledger lines.
- The Kodak suite under `tests/assets/verification/benchmark/png/` in LFS, as register asset `benchmark.png`.
- A `bench` dispatch input on `ci.yml` and a `bench` job on the ghr pool; the push-triggered portable build compiles
  the harness's C# through a project reference, so its C# cannot rot between dispatches; the NativeAOT publish and
  `png_bench.c` are compiled only by a bench dispatch.
- A committed ledger, `tests/Darkraise.Benchmarks/results.jsonl`.
- The docs that tell a codec epic how to add a row.

Out of scope: turning any row's gate on (Decision 5: a codec epic or M13's "Performance budget met" does); making the
PNG codec faster; rows for formats other than PNG; comparison modes other than `exact`; the Windows editor harness
(`tests/Darkraise.Imaging.Benchmarks`, `tools/bench-imaging.sh`), which stays as it is; arm64, Windows and macOS
measurements (the pool is linux-x64; R58's platform matrix is M1 epic #8).

## 2. Where it stands (checked 2026-11-27)

- `tests/Darkraise.Imaging.Benchmarks` is `net10.0-windows`, references `Darkraise.Win32UI` and
  `Darkraise.Imaging.Testing`, and holds 22 editor rows (`targets/imaging-benchmarks.json`) with absolute targets
  gated only on a CPU matching `Ryzen 7 5800X|Core.* i7-12700`. darkfoto's `dfverify` consumes it. It has no native
  baseline and does not build off Windows.
- `PngCodec.Encode` and `WriteImage` (`src/Darkraise/Imaging/Codecs/Png/PngCodec.cs:119-195`) always write colour
  type 6 (RGBA) at 8 or 16 bits, in IDAT chunks of at most 1 MiB (`IdatChunkBytes`, `PngCodec.cs:20`), through
  `ZLibStream` at `CompressionLevel.Optimal`, which the runtime passes to zlib as `Z_DEFAULT_COMPRESSION`
  (dotnet/runtime `release/10.0`, `DeflateStream.cs:128`, read 2026-11-27), choosing each row's filter with libpng's
  heuristic: the smallest sum of residuals read as signed bytes over all five filters, the first lowest winning
  (`PngFilters.FilterBest`). It writes no ancillary chunks. `PngEncoderOptions` has no settings. `ZLibStream`
  deflates with zlib's default strategy, window bits 15 and memory level 8; libpng 1.6, left alone, switches to
  `Z_FILTERED` whenever row filtering is on and splits IDAT at its own default buffer size (critic and Fable, from
  libpng's source; not checked in this repository), so the native encode sets all of these explicitly (§3.5).
- The PNG codec inflates and deflates through `System.IO.Compression`, whose zlib is the runtime's bundled native
  zlib-ng. The PNG rows therefore compare, for their zlib share, the runtime's zlib-ng with the host's zlib; a later
  managed inflate (R12 lists none) would change that share. Recorded as context, not changed here.
- `CodecRegistry.CreateDefault()` (`CodecRegistry.cs:32`) builds the portable registry; its `DecodeToBuffer(source,
  target: null)` decodes to the codec's native format (`Rgb8` for an 8-bit colour-type-2 PNG, `PngNativeRows.cs:55`),
  and `Encode("png", frames, stream, options)` encodes (`CodecRegistry.cs:128-215`).
- The pool hosts run Debian 13 (trixie) with `cc (Debian 14.2.0-19) 14.2.0` and libpng 1.6.48 (the conformance
  manifest's `reference` block, `tests/assets/verification/conformance/png/manifest.json`). The libpng version differs
  by host (amended 2026-11-29, register sweep 2): bench runs have shown libpng 1.6.57 on one pool host and 1.6.48 on
  the other, so no version is assumed and each report records the one its native tool printed
  (`toolchain.natives.<key>.library`). Whether clang and zlib's
  headers, which NativeAOT's Linux linker step needs, are installed is unknown, and so is whether a job can `sudo`
  (`tools/ci-tool-check.sh` installs only when `sudo -n true` succeeds).
- `Darkraise.Tests` already references one executable project, `Darkraise.Tests.AskpassHost`, which does not set
  `PublishAot` (`tests/Darkraise.Tests/Darkraise.Tests.csproj:27`). Whether a ProjectReference to an executable that
  sets `PublishAot` restores and builds cleanly in a framework-dependent test project is unverified (§Riskiest
  assumption).
- Kodak suite: `https://r0k.us/graphics/kodak/kodak/kodimNN.png`, NN 01-24, fetched 2026-11-27: 24 files,
  15,394,305 bytes, each 8-bit RGB (colour type 2), not interlaced, 768x512 (kodim04, 09, 10, 17, 18, 19 are
  512x768); the SHA-256 pins are in the Appendix. The index page that states the licence answered 401 and 403 to
  scripted requests on 2026-11-27; the release is widely cited as "released by the Eastman Kodak Company for
  unrestricted usage", which the owner accepted (Decision 7).
- `tools/lfs-include.py` selects LFS globs by gate only; `register.json` gates are `commit`, `nightly`, `milestone`,
  and no asset uses `milestone` today.
- The ghr pool shows timing flakes in wall-clock tests (conformance register row #4, ci-on-ghr rows #7 and #8).
  The two pool hosts are separate physical machines (owner, 2026-11-27, Decision 8), so a job on one does not load
  the other; the report still records `systemd-detect-virt` and the host name so a reader can group results by host.

## 3. Design

### 3.1 Layout

```
tests/Darkraise.Benchmarks/
  Darkraise.Benchmarks.csproj     net10.0, Exe, PublishAot, AssemblyName darkraise-bench, references src/Darkraise only
  Program.cs                      `list` and `run`
  BenchProtocol.cs                warm-up, timed passes, JSON line
  Checksum.cs                     the FNV-1a 64 pixel checksum (§3.6)
  Rows/PngDecodeRow.cs
  Rows/PngEncodeRow.cs
  rows.json                       the row table and native tool recipes (§3.3)
  results.jsonl                   the committed ledger, one line per kept dispatch (§3.7)
  README.md                       how to dispatch and how to add a row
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
`corpus=true` dispatches fetch it with `--all`, and nothing there reads it. The convention for every benchmark asset:
its glob is `benchmark/<dir>/**`, holding `<dir>/source.json` and `<dir>/images/`. `source.json`:

```json
{ "schemaVersion": 1, "origin": "Kodak Lossless True Color Image Suite",
  "licence": "released by the Eastman Kodak Company for unrestricted usage",
  "licenceSource": "secondary citation; https://r0k.us/graphics/kodak/ refused scripted reads on 2026-11-27",
  "files": [ { "name": "kodim01.png", "url": "https://r0k.us/graphics/kodak/kodak/kodim01.png",
               "size": 736501, "sha256": "a56e27cb…" } ] }
```

Values in `<…>` and `…` are illustrative here and in the JSON below; the Appendix holds the real pins.

The session fetches the files once, checks every pin, and commits them through LFS on this dev host (git-lfs is
installed here; conformance Decision 4). The pool never contacts r0k.us. `THIRD-PARTY-NOTICES.md` gains the suite's
notice with the same wording and source (Decision 7).

### 3.3 Row table

```json
{ "schemaVersion": 1,
  "natives": {
    "png": { "source": "tools/benchmarks/png_bench.c",
             "build": "cc -O2 -o {out} {source} $(pkg-config --cflags --libs libpng zlib)",
             "tools": ["cc=gcc", "pkg-config=pkg-config", "pkg:libpng=libpng-dev"] } },
  "rows": [
    { "id": "png.decode", "corpus": "benchmark.png", "native": "png", "operation": "decode", "compare": "exact",
      "options": {}, "bar": 2.0, "gated": false },
    { "id": "png.encode", "corpus": "benchmark.png", "native": "png", "operation": "encode", "compare": "exact",
      "options": {}, "bar": 2.0, "gated": false }
  ] }
```

`corpus` is a register asset id; the orchestrator passes every file under `<dir>/images/`, sorted by name. `native`
keys `natives`: `build` is a `bash -c` command with `{source}` and `{out}` substituted, `tools` the
`tools/ci-tool-check.sh` specs it needs. (Amended 2026-11-29, register sweep 2: the build string names `zlib`, as
`rows.json` does, per review amendment A4; `{source}` and `{out}` are substituted already `shlex.quote`d, so a recipe
writes them bare; `load_table` checks every key's type, a natives key matches `^[A-Za-z0-9][A-Za-z0-9._-]*$`, and
each part of a `tools` spec matches `^[A-Za-z0-9][A-Za-z0-9.+_-]*$`, a bad table being a harness error.) `operation` is the tool's first argument. `compare` is the same-work mode
(§3.6): `exact` is the only value M1 implements, and any other value is refused naming it; a lossy codec, a PDF
renderer or OCR adds its mode (a `tolerance:<tolerances.json key>` mode, as R5 resolves tolerances, or an
output-specific one) in its own epic. `options` is passed to both sides verbatim as one `--options <json>` argument
(empty for PNG; a JPEG row would carry quality and subsampling). `bar` is R4's ratio. `gated` false means a row over
its bar is reported, never failed. A row's id is also its managed implementation's id: `darkraise-bench list` prints
the ids it implements, and the orchestrator refuses a table row the executable does not list, and an executable row the
table does not hold.

### 3.4 Managed side

`darkraise-bench list` prints one row id per line. `darkraise-bench run <row> --warmup <w> --passes <p> --options
<json> <file>...` reads every file into memory, creates one `CodecRegistry.CreateDefault()`, then runs the protocol
(§3.6) and prints one JSON object on stdout:

```json
{ "row": "png.decode", "side": "managed", "passesMs": [41.2371, 40.9012, 41.0456, 41.3301, 40.8833],
  "checksum": "9f3c4a1b2c3d4e5f", "bytesOut": null, "runtime": ".NET 10.0.<n>", "aot": true,
  "simd": { "vector128": true, "vector256": false } }
```

`passesMs` holds unrounded doubles. `bytesOut` is null for a decode row and the per-input list of encoded sizes for
an encode row.

- `png.decode`: each pass decodes every input through `DecodeToBuffer` with `target: null` (native format, RGB 8-bit
  for this corpus) and disposes the buffer.
- `png.encode`: before timing, each input is decoded once to RGBA 8-bit, and one `MemoryStream` per input is created;
  each pass encodes every buffer with `Encode("png", …, new PngEncoderOptions())` into that input's stream (length
  reset first), so the last pass's outputs all survive for the checksum.
- `aot` is `!RuntimeFeature.IsDynamicCodeSupported`, true only in a NativeAOT build.
- A failure (an unreadable file, a codec exception, a sample depth other than 8) prints the message on stderr and
  exits 1; an unknown row or option, or `--options` other than `{}` for a PNG row, exits 2.

### 3.5 Native side

`png_bench <decode|encode> --warmup <w> --passes <p> --options <json> <file>...` does the same work with libpng's
classic API and prints the same JSON object with `"side": "native"`, plus `"library": "libpng <png_get_libpng_ver>"`,
`"zlib": "<zlibVersion()>"`, and `"settings"`: for `encode`, `{"deflate": {"level": -1, "strategy": 0,
"windowBits": 15, "memLevel": 8, "bufferSize": 1048576}}`; for `decode`, absent. It refuses any `--options` other than
`{}`.

- `decode`: `png_set_read_fn` over the in-memory file, no transforms (RGB 8-bit stays RGB 8-bit), rows into a buffer
  allocated per image and freed after it.
- `encode`: input decoded once to RGBA 8-bit before timing (`png_set_add_alpha(0xFF, PNG_FILLER_AFTER)`); each pass
  writes colour type 6, bit depth 8, no interlace, `png_set_compression_level(…, Z_DEFAULT_COMPRESSION)`,
  `png_set_compression_strategy(…, Z_DEFAULT_STRATEGY)`, `png_set_compression_window_bits(…, 15)`,
  `png_set_compression_mem_level(…, 8)`, `png_set_compression_buffer_size(…, 1048576)`,
  `png_set_filter(…, 0, PNG_ALL_FILTERS)`, and no ancillary chunk, through `png_set_write_fn` into one growable buffer
  per input, reused across passes. What is matched with `PngCodec.Encode`: colour type, bit depth, interlace, the
  per-row filter heuristic, the chunk types written and the IDAT size, and the zlib level request, strategy, window
  bits and memory level (§2). What is not: the zlib implementation itself (the runtime's zlib-ng against the host's
  zlib), whose level 6 differs in algorithm and output size; the encode row's `sizeRatio` (§3.7) shows that
  difference.
- A libpng error prints the message on stderr and exits 1; bad arguments exit 2.

`run.py` builds it with the `natives.png.build` recipe (§3.3) into a temporary directory (zlib comes with libpng's
link line). No project references libpng, and no C# file imports it.

### 3.6 Protocol and the same-work check

Both sides, per process: read all inputs, run `w` untimed warm-up passes, then `p` timed passes, each timed with a
monotonic clock (`Stopwatch.GetTimestamp`; `clock_gettime(CLOCK_MONOTONIC)`). Then, untimed, the checksum.

**Checksum.** FNV-1a 64 (offset basis `0xcbf29ce484222325`, prime `0x100000001b3`) over, for each input in order, its
width and height as 4-byte big-endian integers and then its rows as RGBA at the decoded sample depth: one byte per
8-bit sample, two big-endian bytes per 16-bit sample, no stride padding. Printed as 16 lowercase hex digits. M1
implements 8-bit samples; a side given another depth exits 1.

- For `decode`, the checksum is over the side's own decode of each input converted to RGBA.
- For `encode`, it is over the side's own decode of each of its encoded outputs from the last pass (one kept output
  per input, §3.4 and §3.5), so a valid encoding of the same pixels gives the decode checksum.

For a `compare: exact` row the orchestrator requires the managed and native checksums equal, and for `encode` both
equal to the decode checksum of the same corpus when both rows ran. A mismatch fails the row: a row whose sides
decoded different pixels measured different work. Other modes are refused until an epic implements them (§3.3).

**Rounds.** Defaults: `w = 1`, `p = 5`, 5 rounds per row. Odd rounds run the managed process, then the native one;
even rounds the native one first. Every process runs under `taskset -c <cpu>`, the same logical CPU for both sides and
every round: the highest-numbered CPU in the orchestrator's own affinity set (`os.sched_getaffinity(0)`), recorded in
the report. The highest-numbered CPU is an arbitrary fixed choice (on a hybrid CPU it can be an efficiency core); both
sides share it and the report records it, so ratios are comparable within one host. One pinned CPU is the protocol
for single-threaded rows; a row whose native reference is multi-threaded adds a `cpus` field in its own epic. Each
process has a 300-second timeout.

### 3.7 Orchestrator and report

Commands:

- `run.py --managed <darkraise-bench> --out <report.json> [--summary <file>] [--rows <id>,…] [--rounds n]
  [--passes p] [--warmup w] [--table <path>] [--assets-root <dir>]`. `--table` defaults to
  `tests/Darkraise.Benchmarks/rows.json`, `--assets-root` to `tests/assets/verification` (the directory holding
  `register.json`); both exist so tests can run `run.py` over a stub table and a temporary assets root.
- `run.py --tools [--table <path>]` prints the tool-check line: every `natives` entry's `tools`, then the harness's own
  (`clang pkg:zlib=zlib1g-dev python3 git-lfs taskset=util-linux`), deduplicated, space-separated.
- `run.py ledger <report.json> <results.jsonl>` appends one compact line and refuses, without writing, a report with
  a non-empty `errors`, any row `error`, or a `runId` already in the ledger. Amended 2026-11-29, register sweep 2: the
  ledger dedupes on run id plus `runAttempt` (a missing or null attempt, in a report or a line, counts as 1), since a
  re-run attempt is a new measurement; and it also refuses, each with a message and no traceback, a report that is
  missing, is not JSON or lacks a key (`cannot read the report: ...`), a commit that is not 40 lowercase hex digits, a
  run id that is `local` or empty, a `runAttempt` that is neither null nor a positive integer, a null `hostname`,
  `cpu`, `pinnedCpu` or `virtualization`, and a `results.jsonl` line that is not a JSON object.

Per row: `managedMs` and `nativeMs` are the medians of all timed passes of that side across its rounds; `ratio` is
`managedMs / nativeMs`; a round's ratio is the median of that round's managed passes over the median of the same
round's native passes, and `spread` is the smallest and largest round ratio. For an encode row, `sizeRatio` is the
managed side's total `bytesOut` over the native side's: a managed encoder that is fast because it compresses worse
shows above 1. It is reported, not bounded, as ratios are in M1. The report:

```json
{ "schemaVersion": 1, "commit": "<GITHUB_SHA, or git rev-parse HEAD when unset>",
  "runId": "<GITHUB_RUN_ID or local>", "runAttempt": 1, "startedUtc": "<ISO 8601>",
  "host": { "hostname": "", "system": "Linux", "cpu": "<model name>", "cpuinfoPath": "/proc/cpuinfo",
            "logicalCpus": 0, "memTotalKb": 0, "kernel": "", "os": "",
            "virtualization": "<systemd-detect-virt>", "pinnedCpu": 0, "loadavgBefore": "", "loadavgAfter": "" },
  "toolchain": { "cc": "", "runtime": "", "aot": true, "simd": { "vector128": true, "vector256": false },
                 "natives": { "png": { "library": "libpng 1.6.48", "zlib": "" } } },
  "protocol": { "rounds": 5, "passes": 5, "warmup": 1 },
  "errors": [],
  "rows": [ { "id": "png.encode", "compare": "exact", "managedMs": 0, "nativeMs": 0, "ratio": 0, "spread": [0, 0],
              "bar": 2.0, "gated": false, "overBar": false, "sizeRatio": 0,
              "nativeSettings": { "deflate": { "level": -1, "strategy": 0, "windowBits": 15, "memLevel": 8,
                                               "bufferSize": 1048576 } },
              "bytesOut": { "managed": [], "native": [] }, "checksum": "",
              "passesMs": { "managed": [[], [], [], [], []], "native": [[], [], [], [], []] },
              "stderr": { "managed": [], "native": [] },
              "error": null } ] }
```

`passesMs` holds one list per round, each of `p` values, for each side. `nativeSettings` is the native side's
`settings` copied verbatim, or null.

Amended 2026-11-29, register sweep 2:

- `runAttempt` is `GITHUB_RUN_ATTEMPT` as a positive integer, or null when it is unset or not one.
- `host.system` is `platform.system()` and is always present. `host.cpuinfoPath` is the file the CPU flags and model
  name were read from: `BENCH_CPUINFO` when that variable is set (tests point it at a fixture file), else
  `/proc/cpuinfo`; a `BENCH_CPUINFO` naming an unreadable file is the x86-64-v3 refusal's "none readable" case. `commit`
  is null when git fails, times out or is missing, and `virtualization` is null when `systemd-detect-virt` is missing,
  times out or prints nothing; `loadavgBefore` and `loadavgAfter` are null when `/proc/loadavg` cannot be read.
- The host block and the toolchain are filled right after the report is created, so a report stopped by a harness
  error, the x86-64-v3 refusal included, still names its host; its toolchain then holds `cc` only, since `runtime`,
  `aot`, `simd` and `natives` come from processes that never ran. A host whose `system` is not `Linux` is refused with
  a harness error before any Linux-only call; its host block has the same keys, with `cpu`, `cpuinfoPath`,
  `memTotalKb`, `os`, `virtualization`, `pinnedCpu` and the load averages null.
- A row's `stderr` holds, for each side, the last 20 non-empty stderr lines of its round-one process (partial output
  when it timed out), empty lists when it printed nothing or never ran, on success as on failure.
- Each result's `side` must be the side that printed it, a managed result's `row` the row id, and a native result's
  `row` `<native key>.<operation>`, except on a provider row, whose reference tool names it
  `data.<provider>.<operation>`, the row id; an encode row's `bytesOut` must be equal across rounds for each side, else the
  error names the side, the input index and both sizes, and the report's `bytesOut` is round one's.
- `read_corpus` checks each file's sha256 against its pin, refusing a pin without `sha256` ("input not pinned by hash:
  <name>") and a mismatch ("input does not match its sha256 pin: <name>").
- When `loadavgAfter`'s one-minute figure is above 2.0 (the harness's own pinned process plus one more), `run.py`
  prints a `::warning::` line; the exit code does not change.

**Ledger line**: commit, run id, run attempt (amended 2026-11-29, register sweep 2), date, host name, CPU, pinned CPU, virtualisation, `toolchain.natives`, runtime,
`simd`, the `protocol` block, and per row `managedMs`, `nativeMs`, `ratio`, `spread`, `sizeRatio` and
`nativeSettings`. `results.jsonl` gets a line for the A2 and A16 dispatches, and afterwards for every dispatch a
session keeps as a baseline (the README says when: a codec change, a host upgrade, a gate decision). A session commits
it; the job never writes to the repository.

**Failures.** The table and input checks for every selected row run before any process starts. A failure tied to a
row (its inputs, its native tool's build, a process, a timeout, the output, the checksum, the compare mode) sets that
row's `error`; `run.py` goes on to the remaining rows and exits 1 at the end. A failure tied to no row (the table and
`list` disagree, an unreadable table) goes in the top-level `errors` array and no process starts. The report is
written in every case.

`--summary` appends a Markdown table (row, managed ms, native ms, ratio, spread, size ratio, bar, gated) and a line
naming the host, CPU, pinned CPU, virtualisation and the managed side's `simd` flags to the file, which the job points
at `$GITHUB_STEP_SUMMARY`. Amended 2026-11-29, register sweep 2: a report with harness errors gets the errors line and
then the host line (a null fact prints as `unknown`), and `--summary` also prints the lines it appends to stdout, so
the job log holds them. Exit codes: 0 when every row ran and agreed and no gated row is over its bar; 1 on a
harness failure (§4) or a gated row over its bar; 2 on bad arguments.

### 3.8 CI

- `ci.yml` gains the input `bench` (boolean, default false); its concurrency group gains `-${{ inputs.bench }}` at
  its end.
- Job `bench`: `if: github.event_name == 'workflow_dispatch' && inputs.bench`, `runs-on: [self-hosted, homelab,
  darkraise-linux]`, `timeout-minutes: 45`. Steps:
  1. The refusal, before checkout: `if: ${{ inputs.windows || inputs.macos || inputs.corpus || inputs.references != ''
     }}` with a constant `run:` that prints `::error::bench runs alone: unset windows, macos, corpus and references`
     and exits 1. No line of the bench job outside an `if:` names `inputs.references`.
  2. Checkout (`lfs: false`).
  3. `tools/ci-host-check.sh --min-free-gb 10`.
  4. Tool check: `tools/ci-tool-check.sh $(python3 tools/benchmarks/run.py --tools)`.
  5. LFS objects as `portable-tests.yml` fetches them (`tools/ci-tool-check.sh git-lfs`, `git lfs install --local
     --skip-smudge`, `git config lfs.storage` to the host cache, then `git lfs pull --include` of
     `tools/lfs-include.py --asset benchmark.png`, skipped when empty).
  6. The repository's `./.github/actions/setup-dotnet`.
  7. `dotnet publish tests/Darkraise.Benchmarks/Darkraise.Benchmarks.csproj -c Release -r linux-x64 -o
     "$RUNNER_TEMP/bench"`.
  8. `python3 tools/benchmarks/run.py --managed "$RUNNER_TEMP/bench/darkraise-bench" --out
     "$RUNNER_TEMP/bench-report.json" --summary "$GITHUB_STEP_SUMMARY"`.
  9. Upload artifact `bench-report` (the report JSON, `retention-days: 90`, `if-no-files-found: warn`,
     `if: always()`).
  10. `dotnet build-server shutdown || true`, `if: always()`, as in `portable-tests.yml:92-94`.
- `tools/lfs-include.py` gains `--asset <id>` (repeatable), mutually exclusive with `--gate` and `--all`: it prints
  the globs of the named assets whose storage is `lfs` and exits non-zero naming an unknown id.
- The `portable` job's `if` in `ci.yml` becomes
  `github.event_name != 'workflow_dispatch' || (inputs.references == '' && !inputs.bench)` (the workflow tests'
  `PORTABLE_SKIP` pin changes to it; `CORPUS_WIRING` does not change; `CONCURRENCY_GROUP` gains the bench suffix).
  No build step is added to the portable job: `Darkraise.Tests` references the harness project (§5), so every push
  compiles its C# in Release. Neither build runs the NativeAOT compiler; only a bench dispatch does.
- **When to dispatch** (README, A2, A16): a bench dispatch is made only after `tools/ci-wait.sh <sha>` shows the
  commit's push run finished, and with no other run of this repository in progress.

### 3.9 Docs

`tests/Darkraise.Benchmarks/README.md`: the protocol, the same-work check and checksum, the report and ledger fields,
when and how to dispatch, when to keep a ledger line, and the steps to add a row (managed row class, native tool or
operation, `rows.json` entry, corpus asset with pins). `CLAUDE.md`: the `bench` input in the CI paragraph, and
`Darkraise.Benchmarks` in Tests & Samples beside, and distinguished from, `Darkraise.Imaging.Benchmarks`.

## 4. Error handling

Harness failures, each exit 1 from `run.py` naming the row (or, for a failure tied to no row, in `errors`), the side
and the cause: a process exits non-zero, times out, or prints anything but one JSON object; a row in `rows.json` that
`darkraise-bench list` does not print, or the reverse; a row whose `compare` mode is not implemented; a managed result
with `aot: false` ("not a NativeAOT build"); `passesMs` not holding exactly `p` positive values per round; a checksum
disagreement (§3.6); an input missing or still an LFS pointer (checked by size against `source.json` before any
process starts); the native tool failing to build. For a failing child process or build, `run.py` keeps the last 20
lines of its stderr, prints them as `::error::` lines, and stores them in the row's `error`. Other rows still run
(§3.7). A ratio over the bar on an ungated row is not a failure: the row is marked `overBar` and the summary says
"over 2.0x (not gated)".

## 5. Testing

- `tools/tests/test_bench_run.py` drives `run.py` with `--table` naming a table whose native `source` is a stub script
  and whose `build` is `cp {source} {out}`, a stub `darkraise-bench`, and `--assets-root` naming a temporary assets
  root; the stubs print canned JSON and record their call order and `taskset` CPU in a file. It covers medians, ratio,
  spread and size ratio; round order and pinning; every §4 failure, its kept stderr, and that other rows still run;
  gating; the report fields and the summary table; `--tools`; `ledger`.
- `tools/tests/test_workflows.py`: the `bench` job's trigger, runner labels, the refusal as step one with no
  `inputs.references` outside an `if:`, artifact and retention; the new `PORTABLE_SKIP` and `CONCURRENCY_GROUP` pins.
- `tools/tests/test_lfs_include.py`: `--asset`, and that `--gate commit` does not print the benchmark glob.
- `tools/tests/test_benchmark_corpus.py`: every file under `benchmark/png/images` matches its `source.json` size and
  SHA-256 when fetched (and is an LFS pointer naming that SHA-256 when not), no file is unpinned, and
  `git check-attr filter` reports `lfs` for the images and not for `source.json`. It also reads `png_bench.c` for the
  five `png_set_compression_*` calls (A17).
- `tests/Darkraise.Tests/Benchmarks/BenchRowsTests.cs` (portable suite) runs `PngDecodeRow` and `PngEncodeRow` over two
  small generated PNGs: `p` positive pass times, the decode checksum equal to the §3.6 checksum of the registry's RGBA
  8-bit decode, and the encode checksum equal to the decode checksum. The test project references the harness project,
  which also makes every push compile the harness.
- The native tool runs only in the bench job; the dispatches (A2, A16) are its test.

## Acceptance

A1. [test, high] `rows.json` holds exactly `png.decode` and `png.encode`, each with corpus `benchmark.png`, native `png`, compare `exact`, empty options, bar 2.0 and `gated` false, and `run.py` refuses, in `errors` and before any process starts, a table whose rows differ from what `darkraise-bench list` prints, naming the extra or missing id; a row whose `compare` mode is not `exact` gets an `error` naming the mode.
A2. [demo, high] `ci.yml` dispatched on the feature branch with `bench=true` and no other input, after the commit's push run finished, runs only the `bench` job, on the pool; it publishes `darkraise-bench` with NativeAOT, runs both rows for 5 interleaved rounds of 5 timed passes per side on one pinned CPU, writes a summary table with managed ms, native ms, ratio, spread, size ratio, bar and the host line, uploads `bench-report` kept 90 days, and succeeds whatever the ratios; its `run.py ledger` line is committed to `results.jsonl`.
A3. [test, neg, high] `run.py` exits 1 naming the row and both checksums when the managed and native checksums of a row differ, or an encode checksum differs from the decode checksum, and reports no ratio for that row.
A4. [test, neg, high] `run.py` exits 1 with "not a NativeAOT build" when the managed side reports `aot: false`.
A5. [test, high] A gated row over its bar makes `run.py` exit 1 with the report written; an ungated row over its bar exits 0 and the summary marks it "over 2.0x (not gated)".
A6. [test, high] `managedMs` and `nativeMs` are the medians of all timed passes per side, `ratio` is their quotient, `spread` is the smallest and largest per-round ratio, an encode row's `sizeRatio` is the managed total `bytesOut` over the native one, `passesMs` holds one list of `p` values per round per side, the processes run managed-first in odd rounds and native-first in even rounds for the round count asked, and every process runs under `taskset -c` on the same CPU, which the report records.
A7. [test, neg, high] `run.py` exits 1 naming the row and side when a process exits non-zero, passes its timeout, prints anything but one JSON object, or returns other than `p` positive pass times, printing the last 20 lines of that process's stderr as `::error::` lines and storing them in the row's `error`, and still runs the remaining rows; and before starting any process when an input is missing or is still an LFS pointer.
A8. [test, high] The report holds `schemaVersion`, `commit`, `runId`, `runAttempt`, `startedUtc`, the `host` block (hostname, system, CPU model, the CPU-info path, logical CPUs, memory, kernel, OS, virtualisation, pinned CPU, load average before and after), the `toolchain` block (cc, runtime, `aot`, `simd`, and `natives` with each tool's library and zlib), the `protocol` block, `errors`, and per row the fields of §3.7, `nativeSettings` and `stderr` included (amended 2026-11-29, register sweep 2).
A9. [test, high] `BenchRowsTests`: over two generated PNGs, `PngDecodeRow` returns `p` positive pass times and the §3.6 checksum of the registry's RGBA 8-bit decode, and `PngEncodeRow` returns a checksum equal to that decode checksum.
A10. [test, neg, high] The workflow tests assert that the `bench` job runs only from a dispatch with `bench` true, only on `[self-hosted, homelab, darkraise-linux]`, has as its first step the refusal that fails with the "bench runs alone" error when `windows`, `macos`, `corpus` or `references` is also set, names `inputs.references` on no line outside an `if:`, and uploads `bench-report` with `retention-days: 90` even on failure; that `PORTABLE_SKIP` is `github.event_name != 'workflow_dispatch' || (inputs.references == '' && !inputs.bench)` and the concurrency group ends in `-${{ inputs.bench }}`; and that a push still runs the portable suite with its Timing and Corpus exclusions unchanged.
A11. [test, high] `tests/Darkraise.Tests/Darkraise.Tests.csproj` references `tests/Darkraise.Benchmarks`, so the push-triggered portable build compiles the harness and a change that breaks it fails a push.
A12. [test, neg, high] `test_benchmark_corpus.py`: every `benchmark/png/images` file matches its `source.json` size and SHA-256 or is an LFS pointer naming it, no file there is unpinned, the images are LFS-tracked and `source.json` is not.
A13. [test, high] `tools/lfs-include.py --asset benchmark.png` prints `tests/assets/verification/benchmark/png/**`; an unknown asset id exits non-zero naming it; `--asset` cannot be combined with `--gate` or `--all`; and `--gate commit` does not print the benchmark glob.
A14. [demo, neg, high] `git diff master -- tests/Darkraise.Imaging.Benchmarks tools/bench-imaging.sh` is empty at the end of the plan, no `*.csproj` or `*.props` names libpng (conformance A17's test still passes), and `darkraise-bench` references only `src/Darkraise`.
A15. [demo, confirmed] `tests/Darkraise.Benchmarks/README.md` gives the steps to add a row; `CLAUDE.md` names the `bench` input and the harness; `THIRD-PARTY-NOTICES.md` and `source.json` carry the Kodak suite's notice as "released by the Eastman Kodak Company for unrestricted usage", with `source.json` recording that the wording comes from secondary citation (Decision 7).
A16. [demo, high] Two `bench=true` dispatches of the same commit, run one after the other (the concurrency group cancels an overlapping one) under §3.8's dispatch conditions, whose reports name the same `host.hostname` (dispatch again until two do, at most four dispatches in all), give for each row two `ratio` values whose larger is at most 1.15 times the smaller. Both ledger lines are committed. If four dispatches give no same-host pair, or the bound is missed, the session stops and brings the ratios and spreads to the owner; it does not change the bound, the rounds or the passes on its own.
A17. [test, high] `png_bench encode` sets the deflate strategy, window bits, memory level and buffer size explicitly and reports them in its `settings.deflate` field as level -1, strategy 0, window bits 15, memory level 8 and buffer size 1048576; `run.py` copies them into the row's `nativeSettings`. (A `tools/tests` check reads `png_bench.c` for the five `png_set_compression_*` calls; the dispatch shows the reported values.)
A18. [test, high] `run.py ledger` appends exactly one JSON line holding the §3.7 ledger fields to the ledger file and refuses, without writing, a report with a non-empty `errors`, any row `error`, a `runId` and `runAttempt` already in the ledger, or any other report or ledger line §3.7 lists as refused (amended 2026-11-29, register sweep 2).
A19. [demo, confirmed] One `windows=true macos=true` dispatch of the branch is green at the end of the plan; if GitHub-hosted runners still refuse to start (billing), A19 becomes a deferred register row tied to codec register row #3 and the branch still finishes (Decision 9).

## Riskiest assumption

That the harness builds and publishes on the pool: `dotnet publish -r linux-x64` with `PublishAot` needs clang (or a
configured gcc) and zlib's development files for its Linux link step, and whether the hosts have them, or let a job
install them through `sudo`, is unknown (§2). Evidence: none yet — unverified — the plan's first task verifies it. It
pushes the harness project, referenced from `Darkraise.Tests`, with one decode and one encode of an in-memory PNG
through `CodecRegistry.CreateDefault()`, and a probe dispatch publishes it with NativeAOT and runs it. This settles
three things: the link toolchain (clang, zlib headers); that the NativeAOT compiler builds the codec path with zero
warnings under `TreatWarningsAsErrors`; and that `Darkraise.Tests`, a framework-dependent executable, restores and
builds with a ProjectReference to an executable that sets `PublishAot`. If the tools are missing and the job cannot
install them, the session stops and asks the owner to install them on the hosts once.

## Critic findings

Architecture critic, 2026-11-27: 0 Blocker, 3 High, 6 Medium, 4 Nit (`.dforge/critic-2026-11-27-portable-benchmark-harness-design-report.md`).

- [High, fixed] The exact-checksum check and row schema fit only lossless codecs, though R10 asks for every R4 row: rows now carry `compare` and `options`, native tools carry their own build recipe (§3.3), and only `exact` is implemented in M1, other modes refused by name.
- [High, fixed] libpng's default `Z_FILTERED` strategy differs from `ZLibStream`'s: the native encode sets strategy, window bits and memory level explicitly and reports them (§3.5, A17).
- [High, fixed] The 90-day artifact was the only record of a baseline: `run.py ledger` appends to the committed `results.jsonl` (§3.7, A2, A18).
- [Medium, fixed] The encode checksum needed outputs a reused buffer overwrote: one output buffer per input (§3.4, §3.5).
- [Medium, fixed] Encode ratio mostly measures zlib-ng against zlib and size was never compared: `sizeRatio` in the report and summary, reported without a bound (§3.7); the zlib difference is stated in §3.5.
- [Medium, fixed] Processes not pinned, fixed order: `taskset` on one CPU, order swapped each round (§3.6, A6).
- [Medium, fixed in part] The bench job does not isolate from other pool jobs: shared hardware is recorded as Unknown, and the report records virtualisation and host (§2, §3.7); listing concurrent pool jobs is not added, since the ledger groups results by host and an Actions query would not see a neighbour's load either.
- [Medium, fixed] Combining `bench` with `macos` or `corpus` silently dropped them: the bench job refuses combined inputs (§3.8, A10).
- [Medium, fixed] A failing child's stderr was lost: the last 20 lines are printed and stored (§4, A7).
- [Nit, fixed] The separate portable build step was redundant: dropped; A11 holds through the project reference.
- [Nit, fixed] `passesMs` precision: unrounded doubles (§3.4).
- [Nit, fixed] LFS and .NET setup under-specified: §3.8 copies the portable job's LFS sequence and names the composite action.
- [Nit, fixed] The example showed `vector256: true`: corrected, and the flags appear in the summary.

## Review rulings

Fable, round 1 (2026-11-27): 27 rulings, 1 undecided (A15, settled by the owner as Decision 7), 0 Blocker and 0 High open
(`.dforge/spec-review-2026-11-27-portable-benchmark-harness-design-1-report.md`).

- 1-3. The three critic High answers stand (compare/options/build recipe; explicit deflate settings; committed ledger).
- 4-11. The design choices made without a question stand: Kodak as distributed, paths on the command line, checked same work, pinned interleaved rounds (with the hybrid-CPU and single-thread note in §3.6), bench runs alone, default NativeAOT instruction set, results kept twice, the row table defines same work.
- 12. A16 keeps the 15% bar, made checkable: sequential same-host dispatches, at most four, larger ratio at most 1.15 times the smaller, a miss goes to the owner; raised to high.
- 13. Native library versions and settings live per native tool (`toolchain.natives`, row `nativeSettings`), not at the top level.
- 14. The checksum is FNV-1a 64 over width, height and RGBA rows at the decoded sample depth, 16 hex digits; M1 implements 8-bit.
- 15. `run.py` gains `--table` and `--assets-root`; the benchmark asset layout convention is stated.
- 16. Row failures set the row's `error` and the other rows still run; failures tied to no row go in `errors`; the report is always written; `ledger` refuses errors and duplicate run ids.
- 17. The refusal is the bench job's first step, an `if:` with a constant `run:`; `inputs.references` appears only in `if:` lines.
- 18. Exact pins: the new `PORTABLE_SKIP`, the concurrency suffix; `CORPUS_WIRING` unchanged.
- 19. Dispatch only after the commit's push run finished and with no other run in progress; the pool hosts' shared hardware is asked at the spec review.
- 20. The first task's probe publishes the real codec path with NativeAOT and checks the `PublishAot` project reference; A19 adds a Windows and macOS dispatch at the end of the plan.
- 21. The ledger line carries `spread` and the `protocol` block.
- 22. `lfs-include.py --asset` is repeatable, exclusive with `--gate` and `--all`, LFS assets only; A13 checks the commit gate leaves the corpus out.
- 23. `passesMs` is grouped by round.
- 24. The native encode matches the 1 MiB IDAT size (`png_set_compression_buffer_size`).
- 25. §1 says only the C# is compiled on a push.
- 26. Line references corrected; the registry is `CodecRegistry.CreateDefault()`.
- 27. The upload warns on missing files; the build-server shutdown runs always; `commit` comes from `GITHUB_SHA` or `git rev-parse HEAD`.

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
