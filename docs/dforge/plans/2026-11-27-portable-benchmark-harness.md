# Portable benchmark harness Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A portable benchmark harness that times the PNG codec's decode and encode, published with NativeAOT, against libpng doing the same work on the same bytes, checks both sides did the same work, and records the managed/native ratio with the host's fingerprint from a `ci.yml` dispatch on the ghr pool, in a report artifact and a committed ledger.

**Architecture:** A new `net10.0` executable `tests/Darkraise.Benchmarks` (`darkraise-bench`) holds the managed side of each row behind one CLI protocol; `tools/benchmarks/png_bench.c` is libpng's side with the same protocol; `tools/benchmarks/run.py` reads the row table `rows.json`, builds the native tool, runs both sides in interleaved rounds pinned to one CPU, checks their checksums, and writes the report, the job summary and ledger lines. The Kodak suite sits in LFS as register asset `benchmark.png` (gate `milestone`), fetched by the bench job through `tools/lfs-include.py --asset`.

**Tech Stack:** .NET 10, C#, NativeAOT (linux-x64), xUnit v3 on Microsoft Testing Platform, `System.Text.Json.Utf8JsonWriter`, C with libpng 1.6, Python 3 standard library, Git LFS, GitHub Actions on the ghr pool.

**Spec:** docs/dforge/specs/2026-11-27-portable-benchmark-harness-design.md

**Execution:** inline — `claude --model opus --effort high` — highest task total 7 (Tasks 1, 5, 9, 10 and 11) needs the Opus row

**Parallelism:** sequential — inline execution

**Task check:** none — full suite every 3 tasks

**Integration check:** `ALLOW_PUSH=1 git push origin HEAD:feat/portable-benchmark-harness && tools/ci-wait.sh`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: Windows Git Bash, macOS — local: `python3 -m unittest discover -s tools/tests -v`; `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2` — uncovered: Windows Git Bash, macOS

**Worktree setup:** the plan, the spec and the register are committed on `master` in the primary checkout first (`git add -f`), so `git status --short` is empty there; then `git worktree add ../darkraise-framework-portable-benchmark-harness -b feat/portable-benchmark-harness master` (spec `Worktree: worktree`) and `git lfs install --local --skip-smudge` inside it (git-lfs 3.6.1 is installed on the dev host); nothing builds locally

**Plan review:** 2026-11-27 — dforge:judge-opus — executability 14 / coherence 16 / coverage 18 / assumptions 13 (round 1)

## Global Constraints

- No build or test runs on the dev host (CLAUDE.md "CI"), the Python tool tests included. Every check is a push of `feat/portable-benchmark-harness` or a dispatch on it, read with `tools/ci-wait.sh` (push runs; exit 0 green, 1 a job failed, 3 a hosted job, 2 no run) or the Dispatch wait of Contracts. A run's per-test failures are in the Summary step log: `gh api repos/{owner}/{repo}/actions/jobs/<job id>/logs`.
- Pushes go to `feat/portable-benchmark-harness` only, each prefixed `ALLOW_PUSH=1`. Never push `master` or a tag. Never rewrite a pushed commit. Never set `lfs.allowincompletepush`.
- Every check is a push, so a task commits before each push: Step 2's push carries the test commit, Step 4's the implementation.
- A bench dispatch is made only after `tools/ci-wait.sh <sha>` shows the pushed commit's run finished, and with no other run of this repository in progress (`gh run list --status in_progress --limit 5` and `--status queued` both empty) (spec §3.8, Fable ruling 19).
- The work happens in `../darkraise-framework-portable-benchmark-harness` on `feat/portable-benchmark-harness`; the primary checkout stays on `master` and is touched only at the merge (Finish: merge).
- `tests/Darkraise.Imaging.Benchmarks` and `tools/bench-imaging.sh` are not changed (spec A14). `src/Darkraise` is not changed: making the codec faster is out of scope (spec §1).
- No project references libpng or any native library, and no C# file imports one; `png_bench.c` is compiled only by `run.py` (or Task 5's smoke step) on a runner (spec §3.5, A14).
- `darkraise-bench` references only `src/Darkraise/Darkraise.csproj`; it never references `Darkraise.Imaging.Testing` (spec Decisions, "paths on the command line").
- The harness project keeps `TreatWarningsAsErrors`, `AnalysisLevel=latest-recommended` and `IsAotCompatible`; JSON is written with `Utf8JsonWriter` (no reflection serialization, AOT-safe).
- The push run keeps `--filter-not-trait "Category=Timing" --filter-not-trait "Category=Corpus"`, `--minimum-expected-tests 4000` and `--timeout 3600s`; no test is removed and no exclusion trait is added. `BenchRowsTests` and `BenchCommandTests` carry no trait: they time nothing against a bound.
- No ratio is gated: every row in `rows.json` keeps `"gated": false` (spec Decision 5). A16's bound (1.15), rounds (5), passes (5) and warm-up (1) are never changed by the session; a miss goes to the owner (spec A16).
- Commit messages: `<type>(<scope>): <subject>`, type one of feat|fix|docs|style|refactor|test|chore|perf, subject ≤50 chars, imperative, no attribution lines. `docs/dforge/` is git-ignored: `git add -f` there.
- Comments only where the why is non-obvious; never reference the task, the row or the review.
- The spec's `## Review rulings` (Fable round 1) are binding where they refine §3.
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>`, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

- **Dispatch wait** — after the conditions of Global Constraints hold, `gh workflow run ci.yml --ref feat/portable-benchmark-harness -f bench=true` (A19: `-f windows=true -f macos=true` instead); wait 15 s, then `run=$(gh run list --workflow ci.yml --branch feat/portable-benchmark-harness --event workflow_dispatch --limit 1 --json databaseId --jq '.[0].databaseId')` and `gh run watch "$run" --interval 30 --exit-status` (exit 0 green). Artifacts: `gh run download "$run" -n bench-report -D <dir>`. A run's job list: `gh run view "$run" --json jobs --jq '.jobs[] | [.name, .conclusion] | @tsv'`.
- **Plugin scripts** — `scripts/register` is `bash /root/.claude-alt/plugins/cache/darkraise/dforge/5.2.0/scripts/register`.
- **`tools/ci-tool-check.sh <spec>...`** (exists) — each `<spec>` is `<command>`, `<command>=<apt package>`, or `pkg:<module>=<apt package>`; exit 0 when all are present (installing through `sudo -n` when it can), else `::error::<command or module> is not installed on the runner host and the job cannot sudo; install it there once.` and exit 1.
- **`bench` input** — `ci.yml` `workflow_dispatch` input `bench`: `description: Run the portable benchmark harness alone on the pool.`, `type: boolean`, `default: false`.
- **`bench` job** — job id `bench` in `ci.yml`, `if: github.event_name == 'workflow_dispatch' && inputs.bench`, `runs-on: [self-hosted, homelab, darkraise-linux]`, `timeout-minutes: 45`. Final steps in Task 11 (spec §3.8).
- **Refusal step** — the bench job's first step: `name: Refuse combined inputs`, `if: ${{ inputs.windows || inputs.macos || inputs.corpus || inputs.references != '' }}`, `run: |` with the two lines `echo "::error::bench runs alone: unset windows, macos, corpus and references"` and `exit 1`. No line of the bench job other than an `if:` line names `inputs.references`.
- **Concurrency group** (from Task 11) — `ci-${{ github.ref }}-${{ github.event_name }}-${{ inputs.references }}-${{ inputs.corpus }}-${{ inputs.bench }}`.
- **Portable skip** (from Task 11) — `ci.yml`'s `portable` job: `if: github.event_name != 'workflow_dispatch' || (inputs.references == '' && !inputs.bench)`.
- **Probe line** (Task 1, removed in Task 4) — `darkraise-bench probe` prints `probe ok aot=<true|false> vector128=<true|false> vector256=<true|false>` and exits 0; on a pixel mismatch prints `probe failed: pixels differ` on stderr and exits 1.
- **Harness types** — namespace `Darkraise.Benchmarks`, every type `internal`, `InternalsVisibleTo Darkraise.Tests` (csproj item):
  - `Checksum.Of(IReadOnlyList<PixelBuffer> images) -> string` (`Checksum.cs`): spec §3.6 FNV-1a 64 over each image's width and height as 4-byte big-endian integers, then its rows as RGBA 8-bit without stride padding; 16 lowercase hex digits. A buffer whose format is not `PixelFormat.Rgba8` throws `InvalidDataException` with a message starting `checksum needs RGBA 8-bit`. Known answers: one 1x1 image `01 02 03 04` gives `3f01269eb95c3d4d`; one 2x1 image `0a 14 1e 28 32 3c 46 50` gives `9bfaa312fda5b0ac`; the same bytes as 1x2 give `ebd620e313523dbc`; the 1x1 then the 2x1 image in one list give `599ea55aef04d894`.
  - `BenchProtocol.Time(int warmup, int passes, Action pass) -> double[]` (`BenchProtocol.cs`): runs `pass` `warmup` times untimed, then `passes` times, each timed with `Stopwatch.GetTimestamp()` and `Stopwatch.GetElapsedTime(start).TotalMilliseconds`, unrounded; `ArgumentOutOfRangeException` for `warmup < 0` or `passes < 1`.
  - `RowResult(double[] PassesMs, string Checksum, long[]? BytesOut)` — `internal sealed record` in `BenchProtocol.cs`.
  - `PngDecodeRow.Id = "png.decode"`, `PngDecodeRow.Run(CodecRegistry registry, IReadOnlyList<byte[]> inputs, int warmup, int passes) -> RowResult` (`Rows/PngDecodeRow.cs`); `PngEncodeRow.Id = "png.encode"`, `PngEncodeRow.Run(...)` with the same parameters (`Rows/PngEncodeRow.cs`). An input whose decoded native format is not 8-bit throws `InvalidDataException("input <i>: only 8-bit samples are supported")`, `<i>` the 0-based input index.
  - `BenchCommand.Run(string[] args, TextWriter stdout, TextWriter stderr) -> int` (`BenchCommand.cs`); `Program.cs` is the one statement `return BenchCommand.Run(args, Console.Out, Console.Error);` from Task 4.
- **Managed CLI** — `darkraise-bench list` prints `png.decode` and `png.encode`, one per line, exit 0. `darkraise-bench run <row> --warmup <w> --passes <p> --options <json> <file>...` prints one JSON object on one line and exits 0: keys in order `row`, `side` (`"managed"`), `passesMs` (array of `p` unrounded doubles), `checksum` (16 hex), `bytesOut` (null for decode, the per-input encoded sizes for encode), `runtime` (`RuntimeInformation.FrameworkDescription`), `aot` (`!RuntimeFeature.IsDynamicCodeSupported`), `simd` (`{"vector128": Vector128.IsHardwareAccelerated, "vector256": Vector256.IsHardwareAccelerated}`). Exit 2 with stderr `unknown row <id>`, `unknown option <arg>`, `row <id> takes no options` (`--options` other than `{}`), `--passes must be at least 1`, `--warmup must be at least 0`, `no input files`, or `usage: darkraise-bench list | run <row> --warmup <w> --passes <p> --options <json> <file>...` (no or unknown command). Exit 1 with the exception's message on stderr for an unreadable file (the message names the path) or a codec or row exception.
- **Native CLI** — `png_bench <decode|encode> --warmup <w> --passes <p> --options <json> <file>...`: one JSON object on one line, keys `row` (`"png.<operation>"`), `side` (`"native"`), `passesMs`, `checksum`, `bytesOut` (as the managed side), `library` (`"libpng " + png_get_libpng_ver(NULL)`), `zlib` (`zlibVersion()`), and for `encode` only `settings`: `{"deflate": {"level": -1, "strategy": 0, "windowBits": 15, "memLevel": 8, "bufferSize": 1048576}}`. No `runtime`, `aot` or `simd` keys. Exit 2 on bad arguments or `--options` other than `{}` (stderr `png_bench: <reason>`); exit 1 on a libpng error, an unreadable file or a sample depth above 8 (stderr `png_bench: <file>: <message>`). Checksum decode: `png_set_expand`, `png_set_gray_to_rgb`, `png_set_add_alpha(0xFF, PNG_FILLER_AFTER)`, so every 8-bit-or-less input becomes RGBA 8-bit; a 16-bit input exits 1.
- **`rows.json`** — `tests/Darkraise.Benchmarks/rows.json`, exactly spec §3.3's JSON (two rows, `natives.png` with `source`, `build`, `tools`), 2-space indent, trailing newline.
- **`run.py`** — `tools/benchmarks/run.py`, `def main(argv: list[str]) -> int`, the file ends `sys.exit(main(sys.argv[1:]))`; `ROOT` is the repository root (two directories above the script); a relative `natives.<k>.source` resolves against `ROOT`. Commands:
  - `run.py --managed <exe> --out <report.json> [--summary <file>] [--rows <id>,...] [--rounds n] [--passes p] [--warmup w] [--timeout s] [--table <path>] [--assets-root <dir>]`; defaults rounds 5, passes 5, warmup 1, timeout 300, table `ROOT/tests/Darkraise.Benchmarks/rows.json`, assets root `ROOT/tests/assets/verification`.
  - `run.py --tools [--table <path>]` prints one line: every `natives` entry's `tools` in table order, then `clang pkg:zlib=zlib1g-dev python3 git-lfs taskset=util-linux`, first occurrence kept, space-separated. For the real table: `cc=gcc pkg-config=pkg-config pkg:libpng=libpng-dev clang pkg:zlib=zlib1g-dev python3 git-lfs taskset=util-linux`.
  - `run.py ledger <report.json> <results.jsonl>`.
  - Exit codes: 0 every selected row ran and agreed and no gated row is over its bar; 1 a harness failure or a gated row over its bar (the report is written in every case); 2 bad arguments, with stderr `unknown row <id>` for a `--rows` id not in the table.
- **Corpus resolution** — a row's `corpus` is a register asset id in `<assets-root>/register.json`; its `pathGlob` is `benchmark/<dir>/**`; inputs are every file in `<assets-root>/benchmark/<dir>/images/`, sorted by name, checked against `<assets-root>/benchmark/<dir>/source.json` (`files[].name`, `files[].size`).
- **`run.py` messages** — top-level `errors` entries: `row <id> is in the table but darkraise-bench does not list it`, `row <id> is listed by darkraise-bench but not in the table`, `darkraise-bench list failed: exit <n>`, `cannot read the table: <reason>`. Row `error` values (a string: the message, then one line per kept stderr line): `compare mode <mode> is not implemented`, `unknown corpus <id>`, `input missing: <name>`, `input not fetched (LFS pointer or wrong size): <name>`, `input not pinned in source.json: <name>`, `native <key> failed to build: exit <n>`, `<side> process exited <n>`, `<side> process timed out after <s> s`, `<side> printed no single JSON object`, `<side> returned an invalid passesMs: expected <p> positive values`, `not a NativeAOT build`, `checksum differs: managed <a>, native <b>`, `<side> checksums differ between rounds: <a>, <b>`, `encode checksum <x> differs from the decode checksum <y>`. Each row failure prints `::error::<row id> <side or build>: <message>` and then `::error::<line>` per kept stderr line (the last 20). `<side>` is `managed` or `native`.
- **Report** — spec §3.7's JSON exactly. Top-level keys: `schemaVersion` (1), `commit` (`GITHUB_SHA`, else `git rev-parse HEAD`), `runId` (`GITHUB_RUN_ID`, else `local`), `startedUtc` (ISO 8601 with `Z`), `host`, `toolchain`, `protocol`, `errors`, `rows`. `host` keys: `hostname`, `cpu` (`/proc/cpuinfo` `model name`), `logicalCpus` (`os.cpu_count()`), `memTotalKb` (`/proc/meminfo` `MemTotal`), `kernel` (`platform.release()`), `os` (`/etc/os-release` `PRETTY_NAME`), `virtualization` (`systemd-detect-virt` stdout stripped, `unknown` when absent), `pinnedCpu` (`max(os.sched_getaffinity(0))`), `loadavgBefore`, `loadavgAfter` (first three fields of `/proc/loadavg`). `toolchain` keys: `cc` (first line of `cc --version`), `runtime`, `aot`, `simd` (from the first managed result), `natives` (`{<key>: {"library", "zlib"}}` from each native tool's first result). Row keys: `id`, `compare`, `managedMs`, `nativeMs`, `ratio`, `spread`, `bar`, `gated`, `overBar`, `sizeRatio`, `nativeSettings`, `bytesOut`, `checksum`, `passesMs`, `error`; a row that failed has `managedMs`, `nativeMs`, `ratio`, `spread`, `sizeRatio` and `overBar` null; a decode row has `sizeRatio` and `bytesOut` null; an encode row's `bytesOut` is `{"managed": [...], "native": [...]}` from its last round. With a non-empty `errors`, `rows` is `[]`.
- **Summary** — `--summary <file>` appends: the line `| Row | Managed ms | Native ms | Ratio | Spread | Size ratio | Bar | Gated |`, the line `|---|---|---|---|---|---|---|---|`, one line per row `| <id> | <managedMs %.2f> | <nativeMs %.2f> | <ratio %.2f><flag> | <min %.2f>–<max %.2f> | <sizeRatio %.2f or -> | <bar %.1f> | <yes|no> |` where `<flag>` is `, over <bar %.1f>x (not gated)` for an ungated row over its bar and `, over <bar %.1f>x (gated)` for a gated one; a failed row is `| <id> | error: <first line of error> | | | | | <bar> | <gated> |`; then a blank line and `Host <hostname>: <cpu>, pinned CPU <n>, virtualization <v>; managed SIMD vector128 <true|false>, vector256 <true|false>`; with a non-empty `errors`, one line `Harness errors: <errors joined by "; ">` instead of the table.
- **Ledger line** — one compact JSON line (`separators=(",", ":")`) with keys `commit`, `runId`, `startedUtc`, `hostname`, `cpu`, `pinnedCpu`, `virtualization`, `natives`, `runtime`, `simd`, `protocol`, `rows`; each row `{id, managedMs, nativeMs, ratio, spread, sizeRatio, nativeSettings}`. Refusals, exit 1 and the ledger file unchanged: `ledger refused: the report has errors`, `ledger refused: row <id> has an error`, `ledger refused: run <runId> is already in the ledger`. The ledger file is `tests/Darkraise.Benchmarks/results.jsonl`, created by the first append.
- **`tools/lfs-include.py --asset <id>`** (from Task 9) — repeatable; in the same mutually exclusive group as `--gate` and `--all`; prints the comma-joined `tests/assets/verification/<pathGlob>` of the named assets whose storage is `lfs`, in register order; an id not in the register exits 2 with stderr `unknown asset <id>`. `--gate` and `--all` output unchanged.
- **Benchmark corpus** — `tests/assets/verification/benchmark/png/source.json` (git) per spec §3.2 (`schemaVersion` 1, `origin`, `licence`, `licenceSource`, `files` sorted by name, each `{name, url, size, sha256}` from the spec Appendix), `tests/assets/verification/benchmark/png/images/kodimNN.png` (LFS). `.gitattributes` line `tests/assets/verification/benchmark/*/images/** filter=lfs diff=lfs merge=lfs -text`. Register entry `{"id": "benchmark.png", "kind": "corpus", "requirementIds": ["R4", "R10"], "owningDoc": "tests/Darkraise.Benchmarks/README.md", "pathGlob": "benchmark/png/**", "storage": "lfs", "gate": "milestone", "provenance": "Kodak Lossless True Color Image Suite, via r0k.us"}`, appended last.
- **Artifact** — `bench-report`, holding `$RUNNER_TEMP/bench-report.json`, `retention-days: 90`, `if-no-files-found: warn`, `if: always()`.
- **Register rows** — this spec's register `docs/dforge/registers/2026-11-27-portable-benchmark-harness.md`, row 1 (R10, A1-A19).

## Assumptions (evidence)

- The pool hosts have, or let a job install, clang and zlib's headers for NativeAOT's link step, and the NativeAOT compiler builds the codec path warning-free — unverified — Task 1 verifies it (spec Riskiest assumption; if the tools are missing and the job cannot `sudo`, the session stops and asks the owner to install them on the hosts once).
- `Darkraise.Tests`, a framework-dependent executable, restores and builds with a ProjectReference to an executable that sets `PublishAot` — unverified — Task 1 verifies it (Fable ruling 20). The known failure mode is NETSDK1150/NETSDK1151 (self-contained mismatch); Task 1's fallback is `<ValidateExecutableReferencesMatchSelfContained>false</ValidateExecutableReferencesMatchSelfContained>` in `Darkraise.Tests.csproj`.
- `origin/master`'s `ci.yml` declares `workflow_dispatch`, and a dispatch with `--ref feat/...` accepts inputs only the branch's `ci.yml` declares — conformance plan Task 1 dispatched `references` this way (run history, 2026-11-27).
- `taskset` (util-linux) is on the pool hosts — unverified — Task 7's tool tests call it on the pool, and Task 11's tool check names `taskset=util-linux`.
- Adding a job to `ci.yml` breaks no workflow test — `tools/tests/test_workflows.py` checks named jobs only (`test_no_push_job_names_a_hosted_image` scans hosted images; the bench job names none) (read 2026-11-27).
- The tool tests run only on the Linux pool, not on macOS or Windows — `.github/workflows/portable-tests.yml` "Tool tests" step is in the `linux` job only (read 2026-11-27), so `test_bench_run.py` may use `taskset` and `os.sched_getaffinity`.
- `ImagingAssemblyTests` runs `CheckCompleteness` over the real `register.json`, which requires each asset's glob to match at least one file (an LFS pointer counts) — `tests/Darkraise.Imaging.Testing/AssetRegister.cs:77-100`, `tests/Darkraise.Tests/Imaging/Architecture/ImagingAssemblyTests.cs:58`; so the `benchmark.png` entry lands in the same commit as its files (Task 10).
- APIs — `CodecRegistry.DecodeToBuffer(IByteSource source, int frame = 0, DecodeLimits? limits = null, PixelFormat? target = null, ...)` and `Encode(string formatId, IEnumerable<EncodeFrame> frames, Stream output, EncoderOptions options, ...)` (`src/Darkraise/Imaging/Codecs/CodecRegistry.cs:128,193`); `EncodeFrame(PixelBuffer Buffer, TimeSpan Delay = default)`; `PixelBuffer : IDisposable`, `Allocate(int, int, PixelFormat)`, `GetRow(int plane, int y)`; `PixelFormat.Rgba8`, `Rgba16`; `ByteSource.FromMemory` (`Darkraise.IO`); `PngEncoderOptions` (`Darkraise.Imaging.Codecs.Png`) (read 2026-11-27).
- `tests/assets/verification/golden/blend-modes/inputs/backdrop.png` is in git (not LFS), 256x256, 8-bit, colour type 6 — IHDR read 2026-11-27; Task 5's smoke step uses it.
- The Kodak files are in the session scratchpad `kodak/` directory (fetched 2026-11-27); if a reboot cleared it, Task 10 fetches them again from the spec's URLs and checks every pin before use.
- The four FNV-1a 64 known answers in Contracts (Harness types) — computed 2026-11-27 with an independent Python FNV-1a 64 (offset `0xcbf29ce484222325`, prime `0x100000001b3`, 64-bit mask) over `struct.pack('>II', w, h)` followed by the listed bytes, per image in list order.
- The full suite last passed in 344 s and 366 s (`.dforge/suites.tsv`), above the 300 s fast-suite bar, so the Task check is rule 4.
- The CI line's `local:` commands are ci-parity's record of what the pool runs; here they run only on the pool (Global Constraints), never on the dev host.
- `run.py --timeout` is not in spec §3.7's command line: it exists, like `--table` and `--assets-root` (Fable ruling 15), so A7's timeout case runs in a test in seconds; its default is the spec's 300 s.
- Plan review round 1 scored assumptions 13 (borderline): its four Important and seven Minor findings are fixed in this plan (stub environment, argparse message, known-answer evidence, a pool test for the slnx entry); no second round runs, since no finding was Critical and no score was 8 or below.
- Rule S split the outline's harness skeleton and corpus tasks: Task 1 carries the probe code verbatim (only the dispatch can pin it, and Task 4 replaces it), the slnx entry moves to Task 12, and `THIRD-PARTY-NOTICES.md` moves to Task 12 with the other docs.

## Task index

1. Pool probe: harness project, test reference and bench job
2. Checksum and timing protocol
3. PNG decode and encode rows
4. The managed CLI
5. libpng side and the smoke dispatch
6. Orchestrator: table, preflight and native build
7. Orchestrator: rounds, pinning, statistics and checks
8. Orchestrator: summary and ledger
9. LFS include by asset
10. Kodak corpus in LFS
11. Full bench job and the first recorded dispatch
12. Repeatability, docs and final dispatches

---

### Task 1: Pool probe: harness project, test reference and bench job

**Files:**
- Create: `tests/Darkraise.Benchmarks/Darkraise.Benchmarks.csproj`
- Create: `tests/Darkraise.Benchmarks/Program.cs`
- Modify: `tests/Darkraise.Tests/Darkraise.Tests.csproj` (the `ProjectReference` item group)
- Modify: `.github/workflows/ci.yml` (`on.workflow_dispatch.inputs`, new `bench` job)

**Interfaces:**
- Produces: the harness project and `InternalsVisibleTo` (Contracts, Harness types), the `bench` input and `bench` job (Contracts), the Probe line (Contracts).

**Depends on:** none

**Evaluation:** files 2 - spec 1 - coupling 2 - risk 2 = 7

- [ ] **Step 1: No new test, because the probe's checks are the push build and the dispatch: a `Darkraise.Tests` restore or build failure with the new reference fails the push, and a missing link tool, an AOT warning or a codec failure under NativeAOT fails the bench job's publish or probe step**

- [ ] **Step 2: Confirm the worktree setup**

In the worktree, `git config --get filter.lfs.smudge` prints a value holding `--skip-smudge`. No push yet: this task's first push is Step 4.

- [ ] **Step 3: Implement**

1. `tests/Darkraise.Benchmarks/Darkraise.Benchmarks.csproj`, verbatim:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <AssemblyName>darkraise-bench</AssemblyName>
    <RootNamespace>Darkraise.Benchmarks</RootNamespace>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <LangVersion>latest</LangVersion>
    <IsPackable>false</IsPackable>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <AnalysisLevel>latest-recommended</AnalysisLevel>
    <IsAotCompatible>true</IsAotCompatible>
    <PublishAot>true</PublishAot>
    <InvariantGlobalization>true</InvariantGlobalization>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="../../src/Darkraise/Darkraise.csproj" />
  </ItemGroup>
  <ItemGroup>
    <InternalsVisibleTo Include="Darkraise.Tests" />
  </ItemGroup>
</Project>
```

2. `tests/Darkraise.Benchmarks/Program.cs`, the probe (replaced in Task 4), verbatim:

```csharp
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using Darkraise.IO;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Pixels;

if (args is not ["probe"])
{
    Console.Error.WriteLine("usage: darkraise-bench probe");
    return 2;
}

var registry = CodecRegistry.CreateDefault();
using var original = PixelBuffer.Allocate(16, 16, PixelFormat.Rgba8);
for (int y = 0; y < 16; y++)
{
    Span<byte> row = original.GetRow(0, y);
    for (int i = 0; i < row.Length; i++)
        row[i] = (byte)(y * 16 + i);
}
using var encoded = new MemoryStream();
registry.Encode("png", [new EncodeFrame(original)], encoded, new PngEncoderOptions());
using var source = ByteSource.FromMemory(encoded.ToArray());
using var decoded = registry.DecodeToBuffer(source, target: PixelFormat.Rgba8);
for (int y = 0; y < 16; y++)
{
    if (!decoded.GetRow(0, y).SequenceEqual(original.GetRow(0, y)))
    {
        Console.Error.WriteLine("probe failed: pixels differ");
        return 1;
    }
}
string aot = RuntimeFeature.IsDynamicCodeSupported ? "false" : "true";
string v128 = Vector128.IsHardwareAccelerated ? "true" : "false";
string v256 = Vector256.IsHardwareAccelerated ? "true" : "false";
Console.WriteLine("probe ok aot=" + aot + " vector128=" + v128 + " vector256=" + v256);
return 0;
```

   A compile error in this listing (a namespace or an overload the Assumptions' API line misread) is fixed in the listing's spirit and recorded in the task's commit body; the output strings do not change.
3. `Darkraise.Tests.csproj`: add `<ProjectReference Include="../Darkraise.Benchmarks/Darkraise.Benchmarks.csproj" />` after the AskpassHost reference.
4. `ci.yml`: add the `bench` input (Contracts) after `corpus`. Add the `bench` job (Contracts: id, if, runs-on, timeout) after the `references` job with these steps: `actions/checkout@v4` with `lfs: false`; `name: Host check`, `run: tools/ci-host-check.sh --min-free-gb 10`; `name: Tool check`, `run: tools/ci-tool-check.sh clang pkg:zlib=zlib1g-dev`; `uses: ./.github/actions/setup-dotnet`; `name: Publish`, `run: dotnet publish tests/Darkraise.Benchmarks/Darkraise.Benchmarks.csproj -c Release -r linux-x64 -o "$RUNNER_TEMP/bench"`; `name: Probe`, `run: '"$RUNNER_TEMP/bench/darkraise-bench" probe'`; `name: Shut down the build server`, `if: always()`, `run: dotnet build-server shutdown || true`. The concurrency group and the `portable` job's `if` stay as they are until Task 11 (a probe dispatch also runs the portable suite on the other host, which a probe tolerates).

- [ ] **Step 4: Run the checks**

Commit (`feat(bench): probe the NativeAOT harness on the pool`), then `ALLOW_PUSH=1 git push origin HEAD:feat/portable-benchmark-harness && tools/ci-wait.sh`.
Expected: exit 0; the portable job's Build step compiles `darkraise-bench` through the new reference. On NETSDK1150 or NETSDK1151, add the Assumptions' fallback property to `Darkraise.Tests.csproj`, commit (`fix(tests): allow the AOT harness reference`) and push again; any other build error goes to the rulings ladder.
Then the Dispatch wait (Contracts) with `-f bench=true`.
Expected: the `bench` job is green on a pool runner; its Probe step log holds `probe ok aot=true` and the two vector flags; the Tool check step shows clang and zlib present or installed. A Tool check `::error::... cannot sudo` stops the run for the owner (spec Riskiest assumption). Record the host name, the probe line and the publish duration in the commit body of Task 2's first commit.

- [ ] **Step 5: Commit**

Done in Step 4 (`git add tests/Darkraise.Benchmarks tests/Darkraise.Tests/Darkraise.Tests.csproj .github/workflows/ci.yml`).

### Task 2: Checksum and timing protocol

**Files:**
- Create: `tests/Darkraise.Benchmarks/Checksum.cs`
- Create: `tests/Darkraise.Benchmarks/BenchProtocol.cs`
- Test: `tests/Darkraise.Tests/Benchmarks/BenchRowsTests.cs`

**Interfaces:**
- Consumes: the harness project and `InternalsVisibleTo` (Contracts, Harness types).
- Produces: `Checksum.Of`, `BenchProtocol.Time`, `RowResult` (Contracts, Harness types).

**Depends on:** Task 1

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Benchmarks/BenchRowsTests.cs::Checksum_matches_the_known_answers` (unit, a theory over the four Contracts known answers): given `PixelBuffer.Allocate` Rgba8 buffers filled with the listed bytes row by row, asserts `Checksum.Of` returns exactly `3f01269eb95c3d4d`, `9bfaa312fda5b0ac`, `ebd620e313523dbc` and `599ea55aef04d894`; fails today because `Checksum` is not defined.
- `BenchRowsTests.cs::Checksum_refuses_a_format_other_than_rgba8` (unit): given a 1x1 `PixelFormat.Rgb8` buffer, asserts `InvalidDataException` whose message starts `checksum needs RGBA 8-bit`; fails today (no `Checksum`).
- `BenchRowsTests.cs::Time_runs_warmup_untimed_then_returns_one_positive_time_per_pass` (unit): with a pass action that increments a counter and spins until `Stopwatch.GetElapsedTime` exceeds 1 ms, `Time(2, 3, pass)` returns 3 values each `> 0` and the counter is 5; `Time(0, 0, pass)` and `Time(-1, 1, pass)` throw `ArgumentOutOfRangeException`; fails today (no `BenchProtocol`).

The class is `public sealed class BenchRowsTests` in namespace `Darkraise.Tests.Benchmarks`, no trait.

- [ ] **Step 2: Run test to verify it fails**

Commit (`test(bench): pin the checksum and timing protocol`); record Task 1's probe facts in this commit's body. `ALLOW_PUSH=1 git push origin HEAD:feat/portable-benchmark-harness && tools/ci-wait.sh`
Expected: exit 1, the Build step fails with CS0103/CS0246 for `Checksum` and `BenchProtocol`.

- [ ] **Step 3: Implement**

1. `Checksum` (Contracts): `internal static class`; FNV-1a 64 with offset basis `0xcbf29ce484222325` and prime `0x100000001b3`, unchecked multiplication; each image's width then height as 4-byte big-endian, then each row's `Width * 4` bytes from `GetRow(0, y)` (no padding beyond the row's pixels); `ToString("x16", CultureInfo.InvariantCulture)`.
2. `BenchProtocol.Time` and `RowResult` (Contracts) in `BenchProtocol.cs`.

- [ ] **Step 4: Run test to verify it passes**

Commit (`feat(bench): add the pixel checksum and timing`), `ALLOW_PUSH=1 git push origin HEAD:feat/portable-benchmark-harness && tools/ci-wait.sh`
Expected: exit 0; the three tests pass in the Summary table (core suite).

- [ ] **Step 5: Commit**

Done in Steps 2 and 4 (`git add tests/Darkraise.Benchmarks tests/Darkraise.Tests/Benchmarks`).

### Task 3: PNG decode and encode rows

**Files:**
- Create: `tests/Darkraise.Benchmarks/Rows/PngDecodeRow.cs`
- Create: `tests/Darkraise.Benchmarks/Rows/PngEncodeRow.cs`
- Test: `tests/Darkraise.Tests/Benchmarks/BenchRowsTests.cs`

**Interfaces:**
- Consumes: `Checksum.Of`, `BenchProtocol.Time`, `RowResult` (Contracts, Harness types).
- Produces: `PngDecodeRow`, `PngEncodeRow` (Contracts, Harness types).

**Depends on:** Task 2

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Benchmarks/BenchRowsTests.cs::BenchRowsTests`**

A private helper encodes two generated images through `CodecRegistry.CreateDefault()` (`Encode("png", …, new PngEncoderOptions())`): 7x5 and 16x16 `Rgba8`, each sample `(byte)(x * 31 + y * 17 + channel * 7)` with alpha 255 in the first and varying alpha `(byte)(x * 13 + y)` in the second.

- `BenchRowsTests.cs::Decode_row_times_every_pass_and_checksums_the_rgba8_decode` (unit): `PngDecodeRow.Run(registry, inputs, 1, 3)` returns 3 values `> 0`, `BytesOut` null, and `Checksum` equal to `Checksum.Of` over `registry.DecodeToBuffer(ByteSource.FromMemory(input), target: PixelFormat.Rgba8)` of each input, which the test computes itself; fails today because `PngDecodeRow` is not defined.
- `BenchRowsTests.cs::Encode_row_checksum_equals_the_decode_checksum` (unit): `PngEncodeRow.Run(registry, inputs, 1, 3)` returns 3 values `> 0`, a `BytesOut` of length 2 with both values `> 0`, and `Checksum` equal to the decode row's checksum over the same inputs; fails today (no `PngEncodeRow`).
- `BenchRowsTests.cs::Rows_refuse_a_16_bit_input` (unit): given one input encoded from a 2x2 `PixelFormat.Rgba16` buffer, both rows throw `InvalidDataException` with message `input 0: only 8-bit samples are supported`; fails today (no rows).

- [ ] **Step 2: Run test to verify it fails**

Commit (`test(bench): pin the PNG rows`), `ALLOW_PUSH=1 git push origin HEAD:feat/portable-benchmark-harness && tools/ci-wait.sh`
Expected: exit 1, the Build step fails naming `PngDecodeRow` and `PngEncodeRow`.

- [ ] **Step 3: Implement**

1. `PngDecodeRow.Run` (spec §3.4): before timing, wrap every input once in `ByteSource.FromMemory` (sources disposed at the end) and decode each once with `target: null` to check that the native format's sample type is 8-bit (refusal message per Contracts); each timed pass decodes every input with `DecodeToBuffer(source, target: null)` and disposes the buffer; after timing, decode each input to `PixelFormat.Rgba8` and return `Checksum.Of` over them (disposing the buffers).
2. `PngEncodeRow.Run` (spec §3.4): before timing, decode each input to `Rgba8` (with the same 8-bit check on the native format), and create one `MemoryStream` per input; each pass sets every stream's `SetLength(0)` and encodes that input's buffer into it with `Encode("png", [new EncodeFrame(buffer)], stream, new PngEncoderOptions())`; after timing, `BytesOut` is each stream's `Length` and `Checksum` is `Checksum.Of` over each stream's bytes decoded to `Rgba8`.
3. Both rows' `Id` constants per Contracts.

- [ ] **Step 4: Run test to verify it passes**

Commit (`feat(bench): add the PNG decode and encode rows`), `ALLOW_PUSH=1 git push origin HEAD:feat/portable-benchmark-harness && tools/ci-wait.sh`
Expected: exit 0; the six `BenchRowsTests` tests pass (spec A9, A11).

- [ ] **Step 5: Commit**

Done in Steps 2 and 4 (`git add tests/Darkraise.Benchmarks/Rows tests/Darkraise.Tests/Benchmarks`).

### Task 4: The managed CLI

**Files:**
- Create: `tests/Darkraise.Benchmarks/BenchCommand.cs`
- Modify: `tests/Darkraise.Benchmarks/Program.cs` (replace the probe)
- Test: `tests/Darkraise.Tests/Benchmarks/BenchCommandTests.cs`

**Interfaces:**
- Consumes: `PngDecodeRow`, `PngEncodeRow`, `RowResult` (Contracts, Harness types).
- Produces: `BenchCommand.Run` and the Managed CLI (Contracts).

**Depends on:** Task 3

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

Tests call `BenchCommand.Run(args, stdout, stderr)` with `StringWriter`s; the input PNG is a temp file written from a 4x3 `Rgba8` buffer encoded through the registry, deleted in `Dispose`.

- `tests/Darkraise.Tests/Benchmarks/BenchCommandTests.cs::List_prints_the_row_ids` (unit): `["list"]` returns 0 and stdout equals `png.decode` + newline + `png.encode` + newline; fails today because `BenchCommand` is not defined.
- `BenchCommandTests.cs::Run_decode_prints_one_json_object` (unit): `["run", "png.decode", "--warmup", "0", "--passes", "2", "--options", "{}", <file>]` returns 0; stdout is one line that `JsonDocument.Parse` reads as an object with property names in order `row, side, passesMs, checksum, bytesOut, runtime, aot, simd`, `row` `png.decode`, `side` `managed`, 2 positive `passesMs`, `checksum` matching `^[0-9a-f]{16}$` and equal to `PngDecodeRow.Run`'s checksum for the same bytes, `bytesOut` null, `runtime` starting `.NET `, `aot` false (a JIT test run), and `simd` with boolean `vector128` and `vector256`; fails today (no `BenchCommand`).
- `BenchCommandTests.cs::Run_encode_reports_bytes_out_per_input` (unit): the same for `png.encode` with the file given twice: `bytesOut` an array of 2 positive integers; fails today.
- `BenchCommandTests.cs::Bad_arguments_exit_two` (unit, theory): `["run", "png.nope", …]` → stderr `unknown row png.nope`; `--options {"q":1}` → `row png.decode takes no options`; `--passes 0` → `--passes must be at least 1`; `--warmup -1` → `--warmup must be at least 0`; `--bogus` → `unknown option --bogus`; no file → `no input files`; `[]` → stderr starts `usage: darkraise-bench`; each returns 2; fails today.
- `BenchCommandTests.cs::Missing_file_exits_one_naming_it` (unit): a path that does not exist returns 1 and stderr contains that path; fails today.

- [ ] **Step 2: Run test to verify it fails**

Commit (`test(bench): pin the managed CLI`), `ALLOW_PUSH=1 git push origin HEAD:feat/portable-benchmark-harness && tools/ci-wait.sh`
Expected: exit 1, the Build step fails naming `BenchCommand`.

- [ ] **Step 3: Implement**

1. `BenchCommand.Run` per Contracts (Managed CLI): parse `list` or `run <row>` with the four options in any order before the files; map row ids to `PngDecodeRow.Run` and `PngEncodeRow.Run` over one `CodecRegistry.CreateDefault()`; read every file with `File.ReadAllBytes` before timing; write the JSON with `Utf8JsonWriter` (keys in the Contracts order, `passesMs` with `WriteNumberValue(double)`), then one newline; catch `IOException`, `UnauthorizedAccessException`, `InvalidDataException` and the codec exceptions (`CodecFaultException` and any `Exception` from a row) into stderr plus exit 1.
2. `Program.cs`: the single statement of Contracts (Harness types); the probe is gone. The bench job's Probe step keeps calling `probe` until Task 5 replaces it; no dispatch runs in between.

- [ ] **Step 4: Run test to verify it passes**

Commit (`feat(bench): add the list and run commands`), `ALLOW_PUSH=1 git push origin HEAD:feat/portable-benchmark-harness && tools/ci-wait.sh`
Expected: exit 0; every `BenchCommandTests` and `BenchRowsTests` test passes.

- [ ] **Step 5: Commit**

Done in Steps 2 and 4 (`git add tests/Darkraise.Benchmarks tests/Darkraise.Tests/Benchmarks`).

### Task 5: libpng side and the smoke dispatch

**Files:**
- Create: `tools/benchmarks/png_bench.c`
- Create: `tools/tests/test_benchmark_corpus.py`
- Modify: `.github/workflows/ci.yml` (the `bench` job's Tool check and Probe steps)

**Interfaces:**
- Consumes: the Managed CLI (Contracts).
- Produces: the Native CLI (Contracts).

**Depends on:** Task 4

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_benchmark_corpus.py::PngBenchSourceTests::test_encode_sets_every_deflate_setting` (unit): reads `tools/benchmarks/png_bench.c` and asserts each regex matches: `png_set_compression_level\(\s*\w+\s*,\s*Z_DEFAULT_COMPRESSION\s*\)`, `png_set_compression_strategy\(\s*\w+\s*,\s*Z_DEFAULT_STRATEGY\s*\)`, `png_set_compression_window_bits\(\s*\w+\s*,\s*15\s*\)`, `png_set_compression_mem_level\(\s*\w+\s*,\s*8\s*\)`, `png_set_compression_buffer_size\(\s*\w+\s*,\s*1048576\s*\)`, `png_set_filter\(\s*\w+\s*,\s*0\s*,\s*PNG_ALL_FILTERS\s*\)` (A17; the reported value is checked by Task 5's smoke dispatch and Task 7's `nativeSettings` test); fails today because the file does not exist.

- [ ] **Step 2: Run test to verify it fails**

Commit (`test(bench): pin the native encode settings`), `ALLOW_PUSH=1 git push origin HEAD:feat/portable-benchmark-harness && tools/ci-wait.sh`
Expected: exit 1, the Tool tests step fails on `test_encode_sets_every_deflate_setting` (`FileNotFoundError`).

- [ ] **Step 3: Implement**

1. `png_bench.c` per Contracts (Native CLI) and spec §3.5: read every file into memory first; `decode` passes use `png_set_read_fn` over the in-memory bytes with no transforms, rows into a buffer allocated per image and freed after it; `encode` decodes each input once to RGBA 8-bit (`png_set_expand`, `png_set_gray_to_rgb`, `png_set_add_alpha(0xFF, PNG_FILLER_AFTER)`) before timing and each pass writes colour type 6, depth 8, no interlace, the six calls of Step 1, no ancillary chunk, through `png_set_write_fn` into one growable buffer per input, reset to length 0 each pass; timing with `clock_gettime(CLOCK_MONOTONIC)`, `passesMs` printed with `%.17g`; checksum per spec §3.6 (the same FNV-1a 64 as `Checksum`) over the checksum decode of each input (decode) or of each kept output (encode); errors through `png_set_error_fn` and `setjmp`, printed per Contracts. C11, warning-free under `-O2 -Wall -Wextra`.
2. `ci.yml` bench job: the Tool check becomes `tools/ci-tool-check.sh clang pkg:zlib=zlib1g-dev cc=gcc pkg-config=pkg-config pkg:libpng=libpng-dev`; the Probe step is replaced by `name: Smoke`:

```bash
set -euo pipefail
cc -O2 -Wall -Wextra -o "$RUNNER_TEMP/png_bench" tools/benchmarks/png_bench.c $(pkg-config --cflags --libs libpng)
f=tests/assets/verification/golden/blend-modes/inputs/backdrop.png
for op in decode encode; do
  "$RUNNER_TEMP/bench/darkraise-bench" run "png.$op" --warmup 0 --passes 2 --options '{}' "$f" | tee "$RUNNER_TEMP/m-$op.json"
  "$RUNNER_TEMP/png_bench" "$op" --warmup 0 --passes 2 --options '{}' "$f" | tee "$RUNNER_TEMP/n-$op.json"
done
python3 - "$RUNNER_TEMP" <<'EOF'
import json, sys
d = sys.argv[1]
r = {k: json.load(open(f"{d}/{k}.json")) for k in ("m-decode", "n-decode", "m-encode", "n-encode")}
sums = {k: v["checksum"] for k, v in r.items()}
assert len(set(sums.values())) == 1, sums
assert r["m-decode"]["aot"] is True, "not a NativeAOT build"
assert r["n-encode"]["settings"]["deflate"] == {"level": -1, "strategy": 0, "windowBits": 15, "memLevel": 8, "bufferSize": 1048576}
print("smoke ok", sums["m-decode"])
EOF
```

   This step is temporary; Task 11 replaces it with `run.py`.

- [ ] **Step 4: Run test to verify it passes**

Commit (`feat(bench): add the libpng side`), `ALLOW_PUSH=1 git push origin HEAD:feat/portable-benchmark-harness && tools/ci-wait.sh`
Expected: exit 0; `test_encode_sets_every_deflate_setting` passes.
Then the Dispatch wait (Contracts) with `-f bench=true`.
Expected: the bench job is green; the Smoke step log shows the four JSON lines and `smoke ok <16 hex>`: managed and native decode the same pixels, both encodes decode to them, the managed side is NativeAOT and the native settings are the spec's (A17's dispatch half). A checksum mismatch is a same-work bug in one side's checksum decode: fix it (dforge:systematic-debugging) before Task 6.

- [ ] **Step 5: Commit**

Done in Steps 2 and 4 (`git add tools/benchmarks/png_bench.c tools/tests/test_benchmark_corpus.py .github/workflows/ci.yml`).

### Task 6: Orchestrator: table, preflight and native build

**Files:**
- Create: `tests/Darkraise.Benchmarks/rows.json`
- Create: `tools/benchmarks/run.py`
- Test: `tools/tests/test_bench_run.py`

**Interfaces:**
- Consumes: the Managed CLI's `list` (Contracts), `rows.json` and Corpus resolution (Contracts).
- Produces: `run.py`'s commands, exit codes, `errors`, row `error` values and the always-written report skeleton (Contracts: run.py, run.py messages, Report).

**Depends on:** Task 4

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

`test_bench_run.py` runs `run.py` with `subprocess.run([sys.executable, RUN, ...], timeout=120)` over a fixture built in a temp directory per test: an assets root holding `register.json` with asset `benchmark.png` (`pathGlob` `benchmark/png/**`) and `benchmark/png/images/a.png` and `b.png` (a few bytes each) with a matching `source.json`; a table whose `natives.png` has `source` = an executable Python stub `native_stub.py`, `build` = `cp {source} {out}`, `tools` = `["cc=gcc"]`; a managed stub `managed_stub.py`. Both stubs read their behaviour (list output, per-row and per-call `passesMs`, checksum, `bytesOut`, `aot`, `settings`, exit code, stderr lines, sleep seconds, raw stdout) from `$BENCH_STUB/config.json` and append one line per `run` call to `$BENCH_STUB/calls.log`: `<side> <row or operation> cpus=<sorted os.sched_getaffinity(0) joined by ,> passes=<p>`. Default behaviour: list prints the table's ids; each run prints a valid object with `p` values of `1.0` and checksum `1111111111111111`; the managed object adds `runtime` `.NET 10.0.0`, `aot` true and `simd` `{"vector128": true, "vector256": false}`, the native object `library` `libpng 1.6.0` and `zlib` `1.0`. Every `run.py` subprocess the tests start gets the test's environment with `GITHUB_RUN_ID` and `GITHUB_SHA` removed, so reports carry `runId` `local` and a `git rev-parse HEAD` commit on the pool too.

- `tools/tests/test_bench_run.py::RowTableTests::test_real_table_holds_the_two_png_rows` (unit): `tests/Darkraise.Benchmarks/rows.json` loads to exactly spec §3.3's object (A1); fails today because the file does not exist.
- `RowTableTests::test_tools_line` (unit): `run.py --tools` prints exactly `cc=gcc pkg-config=pkg-config pkg:libpng=libpng-dev clang pkg:zlib=zlib1g-dev python3 git-lfs taskset=util-linux` and exits 0; with a fixture table whose two natives repeat `cc=gcc`, `cc=gcc` appears once; fails today (no `run.py`).
- `PreflightTests::test_table_row_not_listed` (integration): list prints only `png.decode`; exit 1, the report's `errors` is `["row png.encode is in the table but darkraise-bench does not list it"]`, `rows` is `[]`, and `calls.log` does not exist (A1); fails today.
- `PreflightTests::test_listed_row_not_in_table` (integration): list adds `png.extra`; `errors` holds `row png.extra is listed by darkraise-bench but not in the table`, exit 1, no `calls.log`; fails today.
- `PreflightTests::test_errors_tied_to_no_row` (integration, two subtests): a `--table` file holding `{` → `errors` has one entry starting `cannot read the table: `; a list stub exiting 5 → `errors` is `["darkraise-bench list failed: exit 5"]`; each exits 1 with `rows` `[]` and no `calls.log`; fails today.
- `PreflightTests::test_compare_mode_not_implemented` (integration): the encode row's `compare` is `tolerance:x`; that row's `error` is `compare mode tolerance:x is not implemented`, the decode row's `error` is null, exit 1 (A1); fails today.
- `PreflightTests::test_input_checks` (integration, three subtests): `source.json` names `c.png` that is absent → both rows' `error` starts `input missing: c.png`; `b.png` is 3 bytes shorter than `source.json` says → `input not fetched (LFS pointer or wrong size): b.png`; an extra `d.png` in `images/` → `input not pinned in source.json: d.png`; each exits 1 with no `calls.log` (A7 inputs); fails today.
- `PreflightTests::test_native_build_failure_keeps_stderr` (integration): `build` = `for i in $(seq 1 25); do echo "line $i" >&2; done; exit 4`; both rows' `error` starts `native png failed to build: exit 4` and contains `line 25` and `line 6` but not `line 5`; stdout holds `::error::png.decode build: native png failed to build: exit 4` and `::error::line 25`; exit 1; fails today.
- `PreflightTests::test_bad_arguments` (unit): `--rows png.nope` exits 2 with stderr `unknown row png.nope`; no `--managed` and no `--tools` exits 2; fails today.
- `PreflightTests::test_report_written_on_failure` (integration): after `test_table_row_not_listed`'s run, the `--out` file parses and holds `schemaVersion` 1, `runId` `local`, a `commit` of 40 hex characters and a `startedUtc` ending `Z`; fails today.

- [ ] **Step 2: Run test to verify it fails**

Commit (`test(bench): pin the orchestrator preflight`), `ALLOW_PUSH=1 git push origin HEAD:feat/portable-benchmark-harness && tools/ci-wait.sh`
Expected: exit 1, the Tool tests step fails on the `test_bench_run` tests.

- [ ] **Step 3: Implement**

1. `rows.json` per Contracts.
2. `run.py` per Contracts: argparse for the run, `--tools` and `ledger` forms (`ledger` only parses its two paths here and exits 2 with `ledger: not implemented`; Task 8 implements it); load the table (failure → `errors` `cannot read the table: <reason>`); run `<managed> list` (non-zero → `errors`); compare ids both ways in table order; then per selected row in table order: the compare check, Corpus resolution and the input checks (missing, then size against `source.json`, then unpinned); build each native tool used by a row still without an error, once, into one `tempfile.mkdtemp()` (`{out}` = `<tmp>/<key>`, `{source}` the resolved absolute source, run with `bash -c`, stderr captured); keep the last 20 stderr lines on failure. Write the report (`schemaVersion`, `commit`, `runId`, `startedUtc`, `errors`, and per row `id`, `compare`, `error`; Task 7 adds the rest) to `--out` in every case, with `json.dump(indent=2)` and a trailing newline; exit per Contracts. No measurement process runs in this task: rows that pass preflight keep `error` null.

- [ ] **Step 4: Run test to verify it passes**

Commit (`feat(bench): add the orchestrator preflight`), `ALLOW_PUSH=1 git push origin HEAD:feat/portable-benchmark-harness && tools/ci-wait.sh`
Expected: exit 0; every `test_bench_run` test passes in the Tool tests step.

- [ ] **Step 5: Commit**

Done in Steps 2 and 4 (`git add tests/Darkraise.Benchmarks/rows.json tools/benchmarks/run.py tools/tests/test_bench_run.py`).

### Task 7: Orchestrator: rounds, pinning, statistics and checks

**Files:**
- Modify: `tools/benchmarks/run.py` (the measurement after preflight)
- Test: `tools/tests/test_bench_run.py`

**Interfaces:**
- Consumes: Task 6's preflight and report skeleton (Contracts: run.py).
- Produces: the complete Report (Contracts) that Task 8's summary and ledger read.

**Depends on:** Task 6

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Extend the test `tools/tests/test_bench_run.py`**

Add the classes below to the file, over the same fixture and stubs.

- `MeasurementTests::test_medians_ratio_spread` (integration): `--rounds 2 --passes 3`; managed decode returns `[10, 20, 30]` then `[40, 50, 60]` on its first and second call, native `[5, 5, 5]` then `[10, 10, 10]`; the decode row has `managedMs` 35.0, `nativeMs` 7.5, `ratio` 35/7.5 within 1e-9, `spread` `[4.0, 5.0]`, `passesMs` `{"managed": [[10,20,30],[40,50,60]], "native": [[5,5,5],[10,10,10]]}` (A6); fails today because no measurement runs.
- `MeasurementTests::test_size_ratio` (integration): encode `bytesOut` managed `[150, 350]`, native `[200, 200]`; the encode row's `sizeRatio` is 1.25 and `bytesOut` is `{"managed": [150, 350], "native": [200, 200]}`; the decode row's `sizeRatio` and `bytesOut` are null (A6); fails today.
- `MeasurementTests::test_round_order_and_pinning` (integration): `--rounds 3 --rows png.decode`; `calls.log` sides in order `managed, native, native, managed, managed, native`; every line's `cpus=` is the single CPU `max(os.sched_getaffinity(0))` of the test process, which equals the report's `host.pinnedCpu`; with `--passes 3` every line has `passes=3` (A6); fails today.
- `ChecksTests::test_checksum_mismatch` (integration): native decode checksum `2222222222222222`; exit 1, the decode row's `error` is `checksum differs: managed 1111111111111111, native 2222222222222222` and its `ratio` is null (A3); fails today.
- `ChecksTests::test_encode_checksum_differs_from_decode` (integration): both encode sides return `3333333333333333`, both decode sides `1111111111111111`; the encode row's `error` is `encode checksum 3333333333333333 differs from the decode checksum 1111111111111111`, `ratio` null, exit 1 (A3); fails today.
- `ChecksTests::test_not_aot` (integration): managed `aot` false; the row's `error` is `not a NativeAOT build`, exit 1 (A4); fails today.
- `ChecksTests::test_process_failures_keep_stderr_and_continue` (integration, four subtests on the decode row's managed side, each asserting the encode row still has a numeric `ratio` and `calls.log` holds `png.encode` lines, and exit 1): exit 3 with 25 stderr lines → `error` starts `managed process exited 3`, contains `line 25` and `line 6` and not `line 5`, stdout holds `::error::png.decode managed: managed process exited 3` and `::error::line 25`; a 5 s sleep with `--timeout 1` → `managed process timed out after 1 s`; raw stdout `hello` and, separately, two objects → `managed printed no single JSON object`; 2 values with `--passes 3`, and separately `[1.0, 0.0, 1.0]` → `managed returned an invalid passesMs: expected 3 positive values` (A7); fails today.
- `GatingTests::test_gated_row_over_bar_fails` (integration): table decode row `gated` true, bar 2.0, ratio 3.0; exit 1, report written, `overBar` true, `error` null (A5); fails today.
- `GatingTests::test_ungated_row_over_bar_passes` (integration): the same with `gated` false; exit 0, `overBar` true (A5); fails today.
- `ReportTests::test_report_fields` (integration): a clean two-row run with native encode `settings` `{"deflate": {"level": -1, "strategy": 0, "windowBits": 15, "memLevel": 8, "bufferSize": 1048576}}`; the report's top-level, `host`, `toolchain`, `toolchain.natives.png`, `protocol` and row key sets equal Contracts' (Report) exactly; `protocol` is `{"rounds": 5, "passes": 5, "warmup": 1}` by default; the encode row's `nativeSettings` equals the stub's `settings` and the decode row's is null; `toolchain.aot` true; `host.loadavgBefore` matches `^\d+\.\d+ \d+\.\d+ \d+\.\d+$` (A8, A17); fails today.

- [ ] **Step 2: Run test to verify it fails**

Commit (`test(bench): pin rounds, statistics and checks`), `ALLOW_PUSH=1 git push origin HEAD:feat/portable-benchmark-harness && tools/ci-wait.sh`
Expected: exit 1, the new `test_bench_run` classes fail in the Tool tests step; Task 6's tests still pass.

- [ ] **Step 3: Implement**

1. After preflight, collect the host block (Contracts: Report) with `loadavgBefore`; pin to `max(os.sched_getaffinity(0))`.
2. Per row without an error, rounds `1..n`: odd rounds managed then native, even rounds native then managed; each process `["taskset", "-c", str(cpu), ...]` with the Managed or Native CLI arguments (`--options` the row's `options` as compact JSON), `subprocess.run(..., capture_output=True, text=True, timeout=<--timeout>)`; validate per Contracts (exit code, timeout, stdout is exactly one JSON object: `json.loads(stdout.strip())` succeeds and is a dict, `passesMs` a list of `p` numbers all `> 0`, managed `aot` true); the first failure sets the row's `error` (with the stderr tail) and the row's remaining rounds are skipped.
3. Statistics with `statistics.median` per Contracts and spec §3.7; checksums: every result of the row must carry the same checksum: the first result's checksum is the reference, and the first result that differs sets `checksum differs: managed <first managed checksum>, native <first native checksum>` when the sides differ, or `<side> checksums differ between rounds: <a>, <b>` when one side's rounds disagree; after all rows, each encode row whose corpus's decode row succeeded must match it; a failed row's numeric fields are null. `overBar` = `ratio > bar`; exit 1 when any row has an error or a gated row is over its bar.
4. `toolchain` from `cc --version` and the first results; `loadavgAfter` at the end.

- [ ] **Step 4: Run test to verify it passes**

Commit (`feat(bench): measure rows in pinned rounds`), `ALLOW_PUSH=1 git push origin HEAD:feat/portable-benchmark-harness && tools/ci-wait.sh`
Expected: exit 0; every `test_bench_run` test passes.

- [ ] **Step 5: Commit**

Done in Steps 2 and 4 (`git add tools/benchmarks/run.py tools/tests/test_bench_run.py`).

### Task 8: Orchestrator: summary and ledger

**Files:**
- Modify: `tools/benchmarks/run.py` (`--summary`, the `ledger` command)
- Test: `tools/tests/test_bench_run.py`

**Interfaces:**
- Consumes: the Report (Contracts).
- Produces: the Summary and Ledger line (Contracts) that Tasks 11 and 12 use.

**Depends on:** Task 7

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Extend the test `tools/tests/test_bench_run.py`**

- `SummaryTests::test_summary_table` (integration): `test_medians_ratio_spread`'s run with `--summary <file>` on a file already holding `existing\n`; the file starts `existing\n`, then holds the two header lines of Contracts (Summary), the decode line `| png.decode | 35.00 | 7.50 | 4.67, over 2.0x (not gated) | 4.00–5.00 | - | 2.0 | no |`, an encode line, and a last line starting `Host ` naming `pinned CPU <max affinity>` and `vector128 true` (A2's table, A5's text); fails today because `--summary` is not implemented.
- `SummaryTests::test_summary_errors` (integration): `test_table_row_not_listed`'s run with `--summary`; the file holds `Harness errors: row png.encode is in the table but darkraise-bench does not list it` and no table header; a run with a row error shows `| png.decode | error: checksum differs: managed 1111111111111111, native 2222222222222222 |` at the start of that row's line; fails today.
- `LedgerTests::test_appends_one_line` (integration): a clean report → `run.py ledger <report> <ledger>` exits 0; the ledger has one line, `json.loads` gives the key set of Contracts (Ledger line) in that order, `rows` holds two objects with exactly the seven row keys and values equal to the report's (A18); fails today.
- `LedgerTests::test_refusals_leave_the_file_unchanged` (integration, three subtests, each comparing the ledger's bytes before and after and asserting exit 1): the same report again → stderr `ledger refused: run local is already in the ledger`; a report with `errors` `["x"]` → `ledger refused: the report has errors`; a report whose decode row has an `error` → `ledger refused: row png.decode has an error` (A18); fails today.

- [ ] **Step 2: Run test to verify it fails**

Commit (`test(bench): pin the summary and ledger`), `ALLOW_PUSH=1 git push origin HEAD:feat/portable-benchmark-harness && tools/ci-wait.sh`
Expected: exit 1 on the four new tests; the rest pass.

- [ ] **Step 3: Implement**

1. `--summary`: append per Contracts (Summary) after the report is written, opening the file in append mode with UTF-8.
2. `ledger`: refuse per Contracts in the order errors, row errors, duplicate `runId` (scanning every existing line's `runId`); otherwise append one compact line and a newline, creating the file when absent.

- [ ] **Step 4: Run test to verify it passes**

Commit (`feat(bench): add the summary and ledger`), `ALLOW_PUSH=1 git push origin HEAD:feat/portable-benchmark-harness && tools/ci-wait.sh`
Expected: exit 0; every `test_bench_run` test passes.

- [ ] **Step 5: Commit**

Done in Steps 2 and 4 (`git add tools/benchmarks/run.py tools/tests/test_bench_run.py`).

### Task 9: LFS include by asset

**Files:**
- Modify: `tools/lfs-include.py` (`main`'s argument group and selection)
- Test: `tools/tests/test_lfs_include.py`

**Interfaces:**
- Produces: `tools/lfs-include.py --asset` (Contracts).

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Extend the test `tools/tests/test_lfs_include.py::LfsIncludeTests`**

- `test_lfs_include.py::LfsIncludeTests::test_asset_selects_named_lfs_assets` (unit): a register with `lfs.a` (lfs, commit, `a/**`), `git.one` (git), `bench.x` (lfs, milestone, `benchmark/x/**`); `--asset bench.x --asset lfs.a` prints `tests/assets/verification/a/**,tests/assets/verification/benchmark/x/**` (register order), and `--asset git.one` prints an empty line; exit 0 (A13); fails today because `--asset` is an unknown argument (exit 2).
- `LfsIncludeTests::test_unknown_asset_exits_two` (unit): `--asset nope` exits 2 with stderr `unknown asset nope` (A13); fails today (argparse's message differs).
- `LfsIncludeTests::test_asset_excludes_gate_and_all` (unit): `--asset lfs.a --gate commit` and `--asset lfs.a --all` both exit 2 with stderr containing `not allowed with argument` (A13); fails today because argparse reports `unrecognized arguments: --asset` instead.

- [ ] **Step 2: Run test to verify it fails**

Commit (`test(lfs): pin selection by asset id`), `ALLOW_PUSH=1 git push origin HEAD:feat/portable-benchmark-harness && tools/ci-wait.sh`
Expected: exit 1, the three new tests fail in the Tool tests step.

- [ ] **Step 3: Implement**

1. Add `--asset` (`action="append"`) to the existing mutually exclusive group; with `--asset`, every named id must be in the register (first unknown → stderr `unknown asset <id>`, exit 2); print the comma-joined globs of the named assets with storage `lfs` in register order. The `--gate` and `--all` paths are unchanged.

- [ ] **Step 4: Run test to verify it passes**

Commit (`feat(lfs): select LFS globs by asset id`), `ALLOW_PUSH=1 git push origin HEAD:feat/portable-benchmark-harness && tools/ci-wait.sh`
Expected: exit 0; every `test_lfs_include` test passes and the push job's LFS step still logs its commit-gate download line.

- [ ] **Step 5: Commit**

Done in Steps 2 and 4 (`git add tools/lfs-include.py tools/tests/test_lfs_include.py`).

### Task 10: Kodak corpus in LFS

**Files:**
- Create: `tests/assets/verification/benchmark/png/images/kodim01.png` … `kodim24.png` (LFS)
- Create: `tests/assets/verification/benchmark/png/source.json`
- Modify: `.gitattributes`, `tests/assets/verification/register.json`
- Test: `tools/tests/test_benchmark_corpus.py`, `tools/tests/test_lfs_include.py`

**Interfaces:**
- Consumes: `--asset` (Contracts).
- Produces: the Benchmark corpus and register entry (Contracts).

**Depends on:** Task 9

**Evaluation:** files 2 - spec 1 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Extend the test `tools/tests/test_benchmark_corpus.py`**

- `test_benchmark_corpus.py::CorpusTests::test_every_image_matches_its_pin` (unit): for every file in `tests/assets/verification/benchmark/png/images`, either its size and SHA-256 equal its `source.json` entry, or its content is an LFS pointer (`version https://git-lfs.github.com/spec/v1`) whose `oid sha256:` and `size` lines equal them; and the directory holds exactly the 24 names of `source.json` (A12); fails today because the directory does not exist.
- `CorpusTests::test_source_json` (unit): `source.json` has `schemaVersion` 1, `licence` `released by the Eastman Kodak Company for unrestricted usage`, a `licenceSource` starting `secondary citation`, and 24 `files` sorted by name whose sizes sum to 15394305 (A12, A15); fails today.
- `CorpusTests::test_attributes` (unit): `git check-attr filter -- <image path>` prints `filter: lfs` for `images/kodim01.png` and `filter: unspecified` for `source.json` (A12); fails today (no `.gitattributes` line, so the image reports `unspecified`).
- `tools/tests/test_lfs_include.py::LfsIncludeTests::test_real_register_selects_the_benchmark_by_asset_only` (unit): over the real `tests/assets/verification/register.json`, `--asset benchmark.png` prints exactly `tests/assets/verification/benchmark/png/**` and `--gate commit` output does not contain `benchmark/` (A13); fails today because the register has no `benchmark.png` (exit 2, `unknown asset benchmark.png`).

- [ ] **Step 2: Run test to verify it fails**

Commit (`test(bench): pin the Kodak corpus`), `ALLOW_PUSH=1 git push origin HEAD:feat/portable-benchmark-harness && tools/ci-wait.sh`
Expected: exit 1, the three `CorpusTests` and `test_real_register_selects_the_benchmark_by_asset_only` fail in the Tool tests step.

- [ ] **Step 3: Implement**

1. Take the 24 files from the scratchpad `kodak/` directory, or fetch them again from `https://r0k.us/graphics/kodak/kodak/kodimNN.png` (curl with a 60 s timeout each) into a new empty directory; `sha256sum` and `stat -c %s` each and compare with the spec Appendix; any mismatch stops the task (rulings ladder). Copy them to `images/`.
2. Add the `.gitattributes` line (Contracts) after the conformance lines; `git add` the images and confirm `git lfs ls-files` lists all 24.
3. Write `source.json` per Contracts from the Appendix (`url` per file, `origin` `Kodak Lossless True Color Image Suite`, `licenceSource` `secondary citation; https://r0k.us/graphics/kodak/ refused scripted reads on 2026-11-27`), 2-space indent, trailing newline.
4. Append the register entry (Contracts) to `register.json` in the file's existing formatting.

- [ ] **Step 4: Run test to verify it passes**

Commit (`feat(bench): add the Kodak corpus in LFS`); the push uploads the 24 LFS objects (`ALLOW_PUSH=1 git push origin HEAD:feat/portable-benchmark-harness && tools/ci-wait.sh`).
Expected: exit 0; the `CorpusTests` pass against LFS pointers (the push job fetches the commit gate only), `test_real_register_selects_the_benchmark_by_asset_only` passes, `ImagingAssemblyTests` passes with the new asset, and the LFS step's download count does not include the Kodak objects.

- [ ] **Step 5: Commit**

Done in Steps 2 and 4 (`git add .gitattributes tests/assets/verification/register.json tests/assets/verification/benchmark tools/tests/test_benchmark_corpus.py tools/tests/test_lfs_include.py`).

### Task 11: Full bench job and the first recorded dispatch

**Files:**
- Modify: `.github/workflows/ci.yml` (concurrency group, `bench` job steps, `portable` job's `if`)
- Test: `tools/tests/test_workflows.py`
- Create: `tests/Darkraise.Benchmarks/results.jsonl` (the first ledger line)

**Interfaces:**
- Consumes: `run.py` (Contracts), `--asset` (Contracts), the Benchmark corpus (Contracts).
- Produces: the final bench job, Concurrency group and Portable skip (Contracts).

**Depends on:** Task 8, Task 10

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Extend the test `tools/tests/test_workflows.py`**

Change the pins `CONCURRENCY_GROUP` and `PORTABLE_SKIP` to the Contracts values (the existing `test_concurrency_group_separates_events` and `test_portable_is_skipped_in_a_references_dispatch` then fail until `ci.yml` follows) and add:

- `test_workflows.py::WorkflowTests::test_bench_job_runs_alone_on_the_pool` (unit): the `bench` job's `if` is `github.event_name == 'workflow_dispatch' && inputs.bench`, its `runs-on` names `self-hosted`, `homelab` and `darkraise-linux` and no hosted image, `timeout-minutes` is 45; its first step's `if:` is `${{ inputs.windows || inputs.macos || inputs.corpus || inputs.references != '' }}` and its run text holds `::error::bench runs alone: unset windows, macos, corpus and references` and `exit 1`; no line of the job that does not start with `if:` (after stripping) contains `inputs.references` (A10); fails today because the first step is the checkout.
- `WorkflowTests::test_bench_job_runs_the_harness_and_keeps_the_report` (unit): the bench job's steps include, in order, a run of `tools/ci-tool-check.sh $(python3 tools/benchmarks/run.py --tools)`, a run holding `python3 tools/lfs-include.py --asset benchmark.png`, `uses: ./.github/actions/setup-dotnet`, the `dotnet publish tests/Darkraise.Benchmarks/Darkraise.Benchmarks.csproj -c Release -r linux-x64` run, a run holding `python3 tools/benchmarks/run.py --managed` and `--summary "$GITHUB_STEP_SUMMARY"`, then an `actions/upload-artifact@v4` step with `if: always()`, `name: bench-report`, `retention-days: 90` and `if-no-files-found: warn`, then the build-server shutdown with `if: always()`; no step is named `Smoke` (A10); fails today.
- The existing push assertions (`test_push_run_fetches_the_commit_gate`, the Test step's exclusions) stay unchanged and pass (A10's last clause).

- [ ] **Step 2: Run test to verify it fails**

Commit (`test(ci): pin the bench job`), `ALLOW_PUSH=1 git push origin HEAD:feat/portable-benchmark-harness && tools/ci-wait.sh`
Expected: exit 1; the two changed pins' tests and the two new tests fail in the Tool tests step.

- [ ] **Step 3: Implement**

1. `ci.yml`: the concurrency group and the `portable` job's `if` per Contracts; the bench job's steps become spec §3.8's ten, in order: the Refusal step (Contracts); checkout (`lfs: false`); Host check; `name: Tool check` with `run: tools/ci-tool-check.sh $(python3 tools/benchmarks/run.py --tools)` (with the comment that the list is split into arguments on purpose, as the references job has); `name: LFS objects` as `portable-tests.yml`'s sequence with `include="$(python3 tools/lfs-include.py --asset benchmark.png)"` and the empty-include guard and download log line; setup-dotnet; Publish; `name: Benchmark` running `python3 tools/benchmarks/run.py --managed "$RUNNER_TEMP/bench/darkraise-bench" --out "$RUNNER_TEMP/bench-report.json" --summary "$GITHUB_STEP_SUMMARY"`; the upload (Contracts: Artifact); the shutdown. The Smoke step is gone.

- [ ] **Step 4: Run test to verify it passes, then the A2 dispatch**

Commit (`feat(ci): run the benchmark harness on dispatch`), `ALLOW_PUSH=1 git push origin HEAD:feat/portable-benchmark-harness && tools/ci-wait.sh`
Expected: exit 0; every workflow test passes; the push run's portable suite is unchanged.
Then the Dispatch wait (Contracts) with `-f bench=true`.
Expected (A2): the run's job list shows `bench` success and `portable`, `windows`, `references` skipped; the job summary holds the table with both rows and the Host line; `gh run download "$run" -n bench-report -D <dir>` gives `bench-report.json` with `errors` `[]`, both rows' `error` null, `protocol` 5/5/1, `toolchain.aot` true, the encode row's `nativeSettings` per A17. A row failure is a harness bug: debug it (dforge:systematic-debugging), fix, push, wait, dispatch again. Record both ratios, spreads and `sizeRatio` for the report to the owner.
Then `python3 tools/benchmarks/run.py ledger <dir>/bench-report.json tests/Darkraise.Benchmarks/results.jsonl` (exit 0), commit (`chore(bench): record the first baseline`), push and `tools/ci-wait.sh` (exit 0).

- [ ] **Step 5: Commit**

Done in Steps 2 and 4 (`git add .github/workflows/ci.yml tools/tests/test_workflows.py tests/Darkraise.Benchmarks/results.jsonl`).

### Task 12: Repeatability, docs and final dispatches

**Files:**
- Create: `tests/Darkraise.Benchmarks/README.md`
- Modify: `CLAUDE.md` (the CI paragraph, Tests & Samples), `THIRD-PARTY-NOTICES.md` (new section), `Darkraise Framework.slnx` (the tests folder)
- Modify: `tests/Darkraise.Benchmarks/results.jsonl` (the A16 lines)
- Test: `tools/tests/test_benchmark_corpus.py`

**Interfaces:**
- Consumes: the final bench job, the Ledger line (Contracts).
- Produces: none.

**Items:** 1

**Depends on:** Task 11

**Evaluation:** files 2 - spec 2 - coupling 0 - risk 1 = 5

- [ ] **Step 1: Extend the test `tools/tests/test_benchmark_corpus.py`**

The README, `CLAUDE.md` and the notice are prose no script reads, and the ledger lines are checked by `run.py ledger` itself (Task 8's tests); the slnx entry gets a pool-run test, since the only CI build of the slnx before the merge is the hosted Windows job that A19 may defer.

- `test_benchmark_corpus.py::HarnessProjectTests::test_solution_lists_the_harness` (unit): `xml.etree.ElementTree.parse("Darkraise Framework.slnx")` succeeds and some `Project` element has `Path` `tests/Darkraise.Benchmarks/Darkraise.Benchmarks.csproj`; fails today because the slnx has no such entry.
- `HarnessProjectTests::test_harness_references_only_core` (unit): the harness csproj's `ProjectReference` `Include` values are exactly `["../../src/Darkraise/Darkraise.csproj"]`, it has no `PackageReference`, and `Darkraise.Tests.csproj` has a `ProjectReference` to `../Darkraise.Benchmarks/Darkraise.Benchmarks.csproj` (A11, A14); passes once written (Task 1 made it true) and guards the finish.

Commit (`test(bench): pin the solution entry`), `ALLOW_PUSH=1 git push origin HEAD:feat/portable-benchmark-harness && tools/ci-wait.sh`
Expected: exit 1, `test_solution_lists_the_harness` fails in the Tool tests step.

- [ ] **Step 2: Write the docs**

1. `README.md` per spec §3.9: the protocol (rounds, order, pinning, warm-up, passes), the same-work check and the checksum layout, the report and ledger fields (pointing at `run.py` rather than restating the schema), when and how to dispatch (Global Constraints' conditions, `gh workflow run ci.yml --ref <branch> -f bench=true`), when to keep a ledger line (a codec change, a host upgrade, a gate decision), and the steps to add a row (a managed row class and its `BenchCommand` entry, a native tool or operation with its `build` recipe and `tools`, the `rows.json` entry with `compare` and `options`, a corpus asset `benchmark/<dir>/**` with `source.json` pins and a `register.json` entry); it names `tests/Darkraise.Imaging.Benchmarks` as the separate Windows editor harness.
2. `CLAUDE.md`: in the CI paragraph, after the `corpus=true` sentence, one sentence: `bench=true` runs only the bench job on the pool (refusing any other input), publishes `darkraise-bench` with NativeAOT, runs `tools/benchmarks/run.py` against libpng and uploads artifact `bench-report`; kept baselines go to `tests/Darkraise.Benchmarks/results.jsonl`. In Tests & Samples, after `Darkraise.Imaging.Benchmarks`, a `Darkraise.Benchmarks` bullet: the portable NativeAOT harness (`net10.0`, `darkraise-bench`) timing codec rows against native references from a `ci.yml` dispatch, distinct from the Windows editor harness.
3. `THIRD-PARTY-NOTICES.md`: a `## Kodak Lossless True Color Image Suite` section after `## PngSuite`: the files' location, their source `https://r0k.us/graphics/kodak/`, the wording `released by the Eastman Kodak Company for unrestricted usage`, and that the wording comes from secondary citation (A15).
4. `Darkraise Framework.slnx`: `<Project Path="tests/Darkraise.Benchmarks/Darkraise.Benchmarks.csproj" />` in the tests folder, in the folder's sort order.

Commit (`docs(bench): document the portable harness`), `ALLOW_PUSH=1 git push origin HEAD:feat/portable-benchmark-harness && tools/ci-wait.sh`
Expected: exit 0; both `HarnessProjectTests` pass.

- [ ] **Step 3: A16 repeatability**

Dispatch (Contracts) with `-f bench=true`, wait for it to finish, download its report; dispatch again only after it finished; repeat until two reports of this same commit name the same `host.hostname`, at most four dispatches in all. For that pair and each row, compute `max(ratio) / min(ratio)`.
Expected: each is at most 1.15. If four dispatches give no same-host pair, or a row misses the bound, stop and put the ratios and spreads of every dispatch on the pending list for the owner (spec A16); do not change the bound, the rounds or the passes.
On success, `run.py ledger` both reports into `results.jsonl` (exit 0 each), commit (`chore(bench): record the repeatability pair`), push, `tools/ci-wait.sh` (exit 0).

- [ ] **Step 4: A14 and A19**

1. `git diff master -- tests/Darkraise.Imaging.Benchmarks tools/bench-imaging.sh` prints nothing; `rg -l libpng -g '*.csproj' -g '*.props'` prints nothing; `rg -n 'ProjectReference' tests/Darkraise.Benchmarks/Darkraise.Benchmarks.csproj` shows only `src/Darkraise/Darkraise.csproj` (A14).
2. Dispatch (Contracts) with `-f windows=true -f macos=true` after the last push run finished.
Expected (A19): the `windows` and `macos` jobs are green. If a hosted job fails to start with GitHub's billing message, run `scripts/register add docs/dforge/registers/2026-11-27-portable-benchmark-harness.md "A19: one windows=true macos=true dispatch of the branch is green (hosted runners refused to start: billing; tied to codec register row #3)"` and `scripts/register set <that register> <new id> deferred --note "hosted runners refused to start (billing) on <date>, run <id>"`, commit it (`git add -f`), and go on; a job that starts and fails is a bug to fix before the finish.

- [ ] **Step 5: Commit**

Done in Steps 2-4.
