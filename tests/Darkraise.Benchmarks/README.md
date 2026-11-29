# Darkraise.Benchmarks

The portable benchmark harness: it times the engine's codecs, published with NativeAOT (`darkraise-bench`), against a
native reference doing the same work on the same bytes (libpng for PNG), and records the managed/native ratio with the
host's fingerprint. It runs only from a `ci.yml` dispatch on the ghr pool.

`tests/Darkraise.Imaging.Benchmarks` is a separate harness: the Windows editor benchmarks with their own targets,
run through `tools/bench-imaging.sh`. Nothing here changes it.

## Pieces

| Piece | Role |
|---|---|
| `tests/Darkraise.Benchmarks` (`darkraise-bench`) | the managed side of each row: `list`, and `run <row> --warmup <w> --passes <p> --options <json> <file>...`, printing one JSON object |
| `tools/benchmarks/png_bench.c` (`png_bench`) | libpng's side: `<decode\|encode> --warmup <w> --passes <p> --options <json> <file>...`, printing the same timing, checksum and `bytesOut` keys plus the library and zlib versions (and the deflate settings for encode); built by `run.py` on the runner |
| `tests/Darkraise.Benchmarks/rows.json` | the row table: each row's corpus, native tool, operation, compare mode, options, bar and `gated` flag, and each native tool's source, build recipe and required tools |
| `tools/benchmarks/run.py` | the orchestrator: preflight, rounds, checks, statistics, report, job summary and ledger |
| `tests/Darkraise.Benchmarks/results.jsonl` | the ledger of kept baselines, one compact JSON line per dispatch |

## Protocol

- From 2026-11-28 the R4 rows measure x86-64-v3: `darkraise-bench` publishes for `linux-x64` and `win-x64` with
  `<IlcInstructionSet>x86-64-v3</IlcInstructionSet>`, so the 256-bit kernel paths run (shared codec primitives spec,
  Decision 7). On x64, `run.py` first reads the first `flags` line of `/proc/cpuinfo` and stops with a harness error
  naming every missing x86-64-v3 flag (`avx2`, `bmi1`, `bmi2`, `fma`, `abm`, `movbe`) before it starts the binary,
  which would otherwise fail at startup. Baselines kept before that date measured the SDK's default instruction set.
- The two sides are not built alike: the managed side runs at x86-64-v3, while `png_bench` is compiled with `cc -O2`
  against the distribution's libpng and zlib, whose versions differ by host (each report records them under
  `toolchain.natives`).
- `BENCH_CPUINFO`, when set, names the file `run.py` reads the CPU flags and model name from in place of
  `/proc/cpuinfo` (the tests point it at a fixture file); the report records the path as `host.cpuinfoPath`, and an
  unreadable file is refused like unreadable flags.
- `run.py` runs only on Linux: on any other `platform.system()` it stops with a harness error before reading `/proc`.
- Every selected row runs `--rounds` rounds (default 5). Odd rounds run the managed side first, even rounds the native
  side first, so neither side always runs warm.
- Each process is pinned with `taskset` to one CPU, the highest in the job's affinity mask (`host.pinnedCpu`).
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
  change.

## Same-work check

Both sides print a checksum of the pixels they produced: FNV-1a 64 over, for each image in input order, its width and
height as 4-byte big-endian integers, then its rows as RGBA 8-bit without stride padding, as 16 lowercase hex digits.
Decode checksums the decoded pixels; encode decodes what it encoded and checksums that. The decode checksum is taken
from a separate decode to RGBA, not from the timed decode's own output (bench register row #5, until its deferred
fix). Every result of a row must carry the same checksum, and an encode row must match its corpus's decode row (a
lossless round trip) when that decode row runs and passes in the same dispatch; select both rows to get that check.
The managed side must report `aot: true`. Any difference fails the row; the other rows still run.

## Report and ledger

`run.py` writes the report (`bench-report.json`, uploaded as artifact `bench-report` for 90 days) for every row
failure and harness error it reports (bad arguments, such as an unknown `--rows` id, exit 2 without one), and
`--summary` appends a Markdown table and a host line to the job summary (after a harness error, the error line and
the host line) and prints the same lines to stdout, so the job log holds them too. The fields are defined by `run.py`
itself (`run`, `host_block`, `report_row`, `summary_lines` and `ledger_line`):

- **Report:** `schemaVersion`, `commit` (null when git fails), `runId` (`local` outside CI), `runAttempt`
  (`GITHUB_RUN_ATTEMPT`, or null), `startedUtc`, `protocol` (`rounds`, `passes`, `warmup`), `errors`, and:
  - `host`: `hostname`, `system`, `cpu`, `cpuinfoPath`, `logicalCpus`, `memTotalKb`, `kernel`, `os`,
    `virtualization`, `pinnedCpu`, `loadavgBefore`, `loadavgAfter`. It is filled before any check, so a report
    stopped by a harness error still names its host; off Linux the Linux-only facts are null.
  - `toolchain`: `cc`, `runtime`, `aot`, `simd`, and `natives` with each tool's `library` and `zlib`. A report stopped
    before any row ran holds `cc` only.
  - per row: `id`, `compare`, `managedMs`, `nativeMs`, `ratio`, `spread`, `bar`, `gated`, `overBar`, `sizeRatio`,
    `nativeSettings`, `bytesOut` (round one's sizes per side, encode rows only), `checksum`, `passesMs`, `stderr`
    (each side's last 20 non-empty stderr lines of round one) and `error`.
- **Ledger line:** `commit`, `runId`, `runAttempt`, `startedUtc`, `hostname`, `cpu`, `pinnedCpu`, `virtualization`,
  `natives`, `runtime`, `simd`, `protocol`, and per row `id`, `managedMs`, `nativeMs`, `ratio`, `spread`, `sizeRatio`
  and `nativeSettings`.

`python3 tools/benchmarks/run.py ledger <report.json> tests/Darkraise.Benchmarks/results.jsonl` appends one line and
refuses, leaving the file unchanged: a report it cannot read or that lacks a key, one with harness errors or a row
error, a commit that is not 40 hex digits, a run id that is `local` or empty, a null host fact (`hostname`, `cpu`,
`pinnedCpu`, `virtualization`), a corrupt `results.jsonl` line, and a run id plus attempt already in the ledger (a
missing attempt counts as 1, so a re-run attempt is a new measurement). The job never writes to the repository: a
session downloads the report and commits the line.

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
   `^[A-Za-z0-9][A-Za-z0-9._-]*$` and each part of a tool spec `^[A-Za-z0-9][A-Za-z0-9.+_-]*$`.
3. **Row entry** in `rows.json`: `id`, `corpus`, `native`, `operation`, `compare` (only `exact` is implemented),
   `options` (passed to both sides as JSON), `bar` and `gated`.
4. **Corpus:** a register asset in `tests/assets/verification/register.json` with `pathGlob` `benchmark/<dir>/**`,
   storage `lfs` and gate `milestone` (so no push fetches it), holding `benchmark/<dir>/source.json` (each file's
   `name`, `url`, `size` and `sha256`) and the files in `benchmark/<dir>/images/`; the bench job fetches it with
   `tools/lfs-include.py --asset <id>`. A new source needs its notice in `THIRD-PARTY-NOTICES.md`.
