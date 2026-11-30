# Fuzz harness Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A fuzz harness that runs any decoder target under SharpFuzz and libFuzzer from a `ci.yml` dispatch on the ghr pool, with a deterministic, time-bounded oracle, a committed corpus and repro store per target replayed on every push, a campaign report and ledger, the `png-decode` sample target, five self-test targets, and one 1-hour proving campaign.

**Architecture:** Targets, the oracle, the contract sink, the PNG CRC repair and the command-line logic live in `tests/Darkraise.Imaging.Testing/Fuzzing/` (core-only, so the portable suite tests and replays them); `tests/Darkraise.Fuzzing` (`darkraise-fuzz`, JIT) is a thin `Main` that forwards to them and wraps campaign mode in SharpFuzz's libFuzzer entry point; `tools/fuzz/run.py` builds the vendored libfuzzer-dotnet driver, instruments `Darkraise.dll`, runs and minimises the campaign, classifies findings by uninstrumented replay, and writes the report, ledger line and summary; a `fuzz` dispatch job in `ci.yml` runs it alone on the pool.

**Tech Stack:** .NET 10, C#, xUnit v3 on Microsoft Testing Platform, SharpFuzz 2.3.0 and SharpFuzz.CommandLine 2.3.0, libFuzzer via clang `-fsanitize=fuzzer`, libfuzzer-dotnet (vendored C), Python 3 standard library, GitHub Actions on the ghr pool.

**Spec:** docs/dforge/specs/2026-11-27-fuzz-harness-design.md

**Execution:** inline — `claude --model opus --effort high` — highest task total 7 (Tasks 1, 3, 8 and 10) needs the Opus row

**Parallelism:** sequential — inline execution

**Task check:** none — full suite every 3 tasks

**Integration check:** `ALLOW_PUSH=1 git push origin HEAD:feat/fuzz-harness && tools/ci-wait.sh`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: Windows Git Bash, macOS — local: `python3 -m unittest discover -s tools/tests -v`; `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2` — uncovered: Windows Git Bash, macOS

**Worktree setup:** the plan, the spec and the registers are committed on `master` in the primary checkout first (`git add -f`), so `git status --short` is empty there; then `git worktree add ../darkraise-framework-fuzz-harness -b feat/fuzz-harness master` (spec `Worktree: worktree`) and `git lfs install --local --skip-smudge` inside it.

**Plan review:** 2026-11-27 — dforge:judge-opus — executability 13 / coherence 17 / coverage 17 / assumptions 13 (round 2)

## Global Constraints

- No build or test runs on the dev host (CLAUDE.md "CI"), the Python tool tests included. Every check is a push of `feat/fuzz-harness` or a dispatch on it, read with `tools/ci-wait.sh` (push runs; exit 0 green, 1 a job failed, 3 a hosted job, 2 no run) or the Dispatch wait of Contracts. A run's per-test failures are in the Summary step log: `gh api repos/{owner}/{repo}/actions/jobs/<job id>/logs`.
- Pushes go to `feat/fuzz-harness` only, each prefixed `ALLOW_PUSH=1`. Never push `master` or a tag. Never rewrite a pushed commit.
- Every check is a push, so a task commits before each push: Step 2's push carries the test commit, Step 4's the implementation.
- A fuzz dispatch is made only after `tools/ci-wait.sh <sha>` shows the pushed commit's run finished, and with no other run of this repository in progress (`gh run list --status in_progress --limit 5` and `--status queued` both empty): a campaign holds a pool host (spec §3.7). The one exception is Task 1's second 5-minute spike dispatch, made while the first spike runs so that it lands on the other host.
- A result that would change a spec figure or design (a budget, a deadline, a fallback the spike table does not name) is not applied: the task stops and the question goes on the auto run's pending list (auto-run.md §Rulings).
- The work happens in `../darkraise-framework-fuzz-harness` on `feat/fuzz-harness`; the primary checkout stays on `master` and is touched only at the merge (Finish: merge).
- Core `Darkraise` and `Darkraise.Imaging.Testing` gain no package reference; SharpFuzz 2.3.0 is referenced only by `tests/Darkraise.Fuzzing` (spec §3.8, A18). `src/Darkraise` changes only to fix a decoder bug a campaign finds (spec Decision 6), each with its repro.
- `tools/fuzz/libfuzzer-dotnet.cc` stays byte-identical to upstream below its origin header (spec Decisions, "vendored unpatched").
- `tests/Darkraise.Fuzzing` publishes neither trimmed nor ReadyToRun (`PublishTrimmed` and `PublishReadyToRun` false), is not AOT, and keeps `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended`.
- The push run keeps `--filter-not-trait "Category=Timing" --filter-not-trait "Category=Corpus"`, `--minimum-expected-tests 4000` and `--timeout 3600s`; no test is removed and no exclusion trait is added. `Category=Fuzz` tests run on every push.
- Tests never create a window HWND (CLAUDE.md); oracle tests that spin release their worker through a flag they own (spec A6).
- Budget figures, deadlines (20 s, 10 s, 60 s), `-timeout=10`, `-max_len=1048576`, `DOTNET_GCHeapHardLimit=0x40000000`, the 8 MiB corpus cap and the 1-300 minute range are copied exactly from the spec; the session never loosens one to make a finding go away.
- Commit messages: `<type>(<scope>): <subject>`, type one of feat|fix|docs|style|refactor|test|chore|perf, subject ≤50 chars, imperative, no attribution lines. `docs/dforge/` is git-ignored: `git add -f` there.
- Comments only where the why is non-obvious; never reference the task, the row or the review.
- The spec's `## Review rulings` are binding where they refine §3.
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>`, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

- **Dispatch wait** — after the conditions of Global Constraints hold, `gh workflow run ci.yml --ref feat/fuzz-harness -f fuzz=<target> -f fuzz_minutes=<m>`; wait 15 s, then `run=$(gh run list --workflow ci.yml --branch feat/fuzz-harness --event workflow_dispatch --limit 1 --json databaseId --jq '.[0].databaseId')` and `gh run watch "$run" --interval 60 --exit-status` (exit 0 green; a finding makes it red by design). Artifacts: `gh run download "$run" -n fuzz-<target> -D <dir>`. Logs: `gh run view "$run" --log`.
- **Plugin scripts** — `scripts/register` is `bash /root/.claude-alt/plugins/cache/darkraise/dforge/5.2.0/scripts/register`.
- **Namespace** — every C# type below is in `Darkraise.Imaging.Testing.Fuzzing`, under `tests/Darkraise.Imaging.Testing/Fuzzing/`, `public` unless stated.
- **`ContractSink`** (`ContractSink.cs`) — `sealed class ContractSink : IFormatChoosingSink`; `ContractSink(bool chooseBgra)`; `string? Violation` (the first violation's message, null when none); `bool BeginSeen`; `ImageHeader? Header` (the header `Begin` received, null before); `IReadOnlyList<int> RowsSeen` (next expected row per plane); `PixelFormat? ChosenFormat`. `ChooseFormat` returns `native` unless `chooseBgra`, then the first entry of `available` with `ChannelOrder.Bgr` and an alpha channel, or `native` when there is none. Violations are recorded, never thrown. Violation messages contain, per rule: `before Begin`, `Begin twice`, `format` (Begin's format differs from the chosen one, or the choice is outside `available`), `ChooseFormat twice`, `ChooseFormat after Begin`, `plane`, `negative row`, `row count`, `height`, `gap`, `repeat`, `stride`, `span`. Rules: spec §3.3.
- **`FuzzTarget`, `FuzzBudgets`, `FuzzContext`** (`FuzzTarget.cs`) — records exactly as spec §3.1. `FuzzContext`: `ContractSink UseSink(bool chooseBgra)` (creates the run's sink; a second call in one run throws `InvalidOperationException`), `ContractSink? Sink` (null until `UseSink`), `CancellationToken CancellationToken`, `void MarkIdentifyDone()`. The oracle creates one context per evaluation and reads `Sink?.Violation` for the `contract` kind.
- **`FuzzVerdict`** (`FuzzVerdict.cs`) — `sealed record FuzzVerdict(FuzzKind Kind, string? Message, string? ExceptionType, string? StackTrace, long MaxRequestBytes, long IdentifyBytes, long BufferBytes, long HeapBytes, TimeSpan Elapsed)`; `enum FuzzKind { Pass, Crash, Hang, Overcap, Contract }`, written in JSON as `pass`, `crash`, `hang`, `overcap`, `contract`.
- **`FuzzOracle`** (`FuzzOracle.cs`) — `sealed class FuzzOracle : IDisposable` (owns the reusable worker thread); `FuzzVerdict Evaluate(FuzzTarget target, ReadOnlyMemory<byte> input, TimeSpan deadline)`; `ContractSink? LastSink` (the sink the last evaluation's target created, null when it created none); `static TimeSpan RunDeadline` = 20 s, `ReplayDeadline` = 10 s, `TheoryDeadline` = 60 s. Precedence and figures: spec §3.1. An `overcap` message names every exceeded figure, in the order `MaxRequest`, `IdentifyBudget`, `BufferBudget`, `HeapCeiling`, each with its measured and allowed bytes. `sealed class FuzzFindingException(FuzzVerdict verdict) : Exception`, message `"<kind>: <message>"`.
- **`PngCrcRepair`** (`PngCrcRepair.cs`) — `static byte[] Repair(ReadOnlySpan<byte> file)`; rules spec §3.2 (never throws, never reads past the input, uses `Darkraise.IO.Crc32.Compute`).
- **`FuzzTargets`** (`FuzzTargets.cs`) — `static IReadOnlyList<FuzzTarget> All`; `static FuzzTarget? Find(string id)`. Ids: `png-decode`, `self-test-crash`, `self-test-hang`, `self-test-overcap`, `self-test-contract`, `self-test-abort`. `PngDecodeTarget.cs` and `SelfTestTargets.cs` hold the definitions.
- **Selector byte** — `mode = selector % 3` (0 native, 1 BGRA choice, 2 top-left-quarter region `new RectI(0, 0, Math.Max(1, width / 2), Math.Max(1, height / 2))` from `Identify`'s size), `repair = (selector / 3) % 2`; seeds use bytes 3, 4, 5 (spec §3.2).
- **`FuzzCli`** (`FuzzCli.cs`) — `static int Main(string[] args, TextWriter stdout, TextWriter stderr, Action<string>? runCampaign)`. Verbs: `list` → one JSON array on stdout, exit 0; `replay <target> <file>` → one JSON line, exit 0 `pass`, 1 other, 2 bad usage or unknown target; `run=<target>` or `run <target>` → calls `runCampaign(targetId)` and returns 0, or exit 2 when the target is unknown. `list` objects: `id`, `instrumentPrefixes`, `sourcePaths`, `budgets` {`maxRequest`, `identifyBudget`, `bufferBudget`, `heapCeiling`}, `dictionary`, `selfTest`. Verdict line: `file`, `kind`, `message`, `exceptionType`, `stackTrace`, `maxRequestBytes`, `identifyBytes`, `bufferBytes`, `heapBytes`, `elapsedMs`. JSON through `Utf8JsonWriter`.
- **`darkraise-fuzz`** — `tests/Darkraise.Fuzzing/Darkraise.Fuzzing.csproj` (`AssemblyName` `darkraise-fuzz`, `net10.0`, `OutputType` `Exe`; `ProjectReference` to `src/Darkraise/Darkraise.csproj` from Task 1 and to `tests/Darkraise.Imaging.Testing/Darkraise.Imaging.Testing.csproj` from Task 5), `Program.cs`. `Main` calls `FuzzCli.Main(args, Console.Out, Console.Error, id => Fuzzer.LibFuzzer.Run(<span action evaluating the target under one FuzzOracle with RunDeadline and throwing FuzzFindingException on a non-pass verdict>))`.
- **Driver** — `tools/fuzz/libfuzzer-dotnet.cc`; built by `clang -O2 -fsanitize=fuzzer tools/fuzz/libfuzzer-dotnet.cc -o <work>/libfuzzer-dotnet`; invoked with exactly one `--target_arg=run=<target>`.
- **`run.py` CLI** — `python3 tools/fuzz/run.py --tools` prints the tool specs on one line (`clang python3 git-lfs`); campaign: `python3 tools/fuzz/run.py --target <id> --minutes <n> --published <dir> --sharpfuzz <exe> [--seeds <dir>]... --out <dir> [--summary <file>] [--repo <dir>]` (`--repo` is the git checkout whose `sourcePaths` make `codeHash` and the clean check, default the repository holding `run.py`, `Path(__file__).resolve().parents[2]`); `codeHash` = SHA-256 hex of the UTF-8 bytes of the `git rev-parse HEAD:<path>` ids in `sourcePaths` order, joined with `"\n"`; take: `python3 tools/fuzz/run.py take <artifact dir> [--repros] [--store <store root>]` (default store root `tests/assets/verification/fuzz`). Exit codes: 0 no finding; 1 a finding; 2 harness error, merge failure or cancellation (spec §3.4).
- **Report and ledger** — `<out>/fuzz-report.json` and the ledger line with exactly the fields of spec §3.5; artifact layout `<out>/{fuzz-report.json, corpus/, findings/, libfuzzer.log}`.
- **Store** — `tests/assets/verification/fuzz/<target>/{corpus/, repros/, <target>.dict, campaigns.jsonl}` with `.gitkeep` in both directories; `tests/assets/verification/fuzz/README.md`; register asset `fuzz.png-decode` (spec §3.6).
- **Tests** — C#: `tests/Darkraise.Tests/Imaging/Fuzzing/{ContractSinkTests, FuzzOracleTests, PngCrcRepairTests, PngDecodeTargetTests, FuzzCliTests, FuzzReplayTests, FuzzStoreTests}.cs`; trait `[Trait("Category", "Fuzz")]` on `FuzzReplayTests` only. Python: `tools/tests/test_fuzz_run.py`, `tools/tests/test_workflows.py`.
- **Workflow strings** — exactly spec §3.7: the concurrency group, the `portable` condition, the `bench` refusal, `fuzz` job `if: github.event_name == 'workflow_dispatch' && inputs.fuzz != ''`, `runs-on: [self-hosted, homelab, darkraise-linux]`, `timeout-minutes: 360`. Inputs: `fuzz` (`type: string`, `default: ''`, `description: Run a fuzz campaign of this target alone on the pool.`), `fuzz_minutes` (`type: number`, `default: 60`, `description: Fuzz campaign length in minutes (1-300).`).

## Assumptions (evidence)

- SharpFuzz and SharpFuzz.CommandLine 2.3.0 (MIT, 2026-06-16) list net10.0 as compatible — https://www.nuget.org/packages/SharpFuzz.CommandLine, read 2026-11-27.
- `sharpfuzz <assembly> <prefixes...>` instruments in place — https://github.com/Metalnem/sharpfuzz/blob/master/docs/fuzzing-dotnet-core.md, read 2026-11-27.
- libFuzzer `-timeout`, `-merge=1`, the number of `--target_arg`, child death and child survival through the driver — unverified — Task 1 verifies it, and records each result and fallback in the spec's riskiest-assumption table.
- SharpFuzz's coverage trace records edges hit on a thread other than the one `Fuzzer.LibFuzzer.Run` calls back on (the oracle's worker thread) — unverified — Task 1 verifies it (`return-thread` against `return`); if only the inline run grows `ft:`, the oracle's threading is a design question for the pending list.
- `PngCodec` refuses image data smaller than `rawBytes / 1032` (`src/Darkraise/Imaging/Codecs/Png/PngCodec.cs:25`, `:88-89`), so a peak fixture of all-zero rows sits at the refusal floor; Task 4's peak fixture uses non-trivial row content and asserts the decode returned.
- `CodecBuffers.AcquiredForTests` is a thread-static hook every PNG buffer goes through — `src/Darkraise/Imaging/Codecs/CodecBuffers.cs:9-23`; `Darkraise.Imaging.Testing` sees core internals — `src/Darkraise/Darkraise.csproj:23`.
- `PngFixture` (`tests/Darkraise.Imaging.Testing/PngFixture.cs`) builds PNG files, chunks with good and bad CRCs, iCCP and XMP chunks — read 2026-11-27.
- The CI line's `local:` commands are what the pool's portable job runs (`.github/workflows/portable-tests.yml:55`, `:61`); on this repository they never run on the dev host (Global Constraints), and the CI line's format requires them named.
- Plan review round 2 scored executability 13 and assumptions 13 (borderline): accepted, because the remaining uncertainty is the spike's (Task 1 verifies it, with a fallback or a pending-list stop per check) and the round's one Critical, fixed after the cap, was ruled by the auto run's Fable batch (2026-11-27), whose replacement test is applied in Task 4.
- Neither pool host has the libFuzzer runtime installed and jobs cannot sudo (Task 1 spike); the `fuzz` job's link check links through a rootless copy of `libclang-rt-<N>-dev` and exports `FUZZ_RESOURCE_DIR` (ledger, Task 1, ruling t1-libfuzzer-runtime).

## Task index

1. Spike: SharpFuzz and libFuzzer on the pool
2. Contract sink
3. Fuzz oracle
4. png-decode and self-test targets
5. darkraise-fuzz command line and notices
6. Store and replay theory
7. run.py campaign and report
8. run.py classification, merge and process control
9. run.py take
10. Fuzz CI job
11. Self-test campaigns on the pool and README
12. Proving campaign

---

### Task 1: Spike: SharpFuzz and libFuzzer on the pool

**Files:**
- Create: `tools/fuzz/libfuzzer-dotnet.cc`
- Create: `tests/Darkraise.Fuzzing/Darkraise.Fuzzing.csproj`
- Create: `tests/Darkraise.Fuzzing/Program.cs`
- Create: `tools/fuzz/spike.sh`
- Modify: `.github/workflows/ci.yml` (inputs, concurrency group, `portable` condition, `bench` refusal, a `fuzz` job running the spike)
- Modify: `tools/tests/test_workflows.py` (the pinned constants)
- Modify: `docs/dforge/specs/2026-11-27-fuzz-harness-design.md` (riskiest-assumption table: a Result column)

**Interfaces:**
- Consumes: none
- Produces: Driver, `darkraise-fuzz` project file, Workflow strings, Dispatch wait (Contracts)

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: No new test, because the spike's output is an answer read from the pool log, and Step 3 updates the existing `tools/tests/test_workflows.py` pins that the workflow change would otherwise break**

- [ ] **Step 2: Vendor the driver**

`gh api repos/Metalnem/libfuzzer-dotnet/commits/master --jq .sha` gives the pin; download `libfuzzer-dotnet.cc` at that sha into a fresh scratch directory, read it in full, copy it to `tools/fuzz/libfuzzer-dotnet.cc` and put above its first line a comment header naming the origin URL, the commit sha, the MIT licence and the owner attestation line of programme spec §5.2. Record from the source, in the commit message body: how many `--target_arg` it keeps and how it reports a child's death.

- [ ] **Step 3: Implement the spike**

1. `Darkraise.Fuzzing.csproj`: `net10.0`, `OutputType` `Exe`, `AssemblyName` `darkraise-fuzz`, `RootNamespace` `Darkraise.Fuzzing`, `Nullable` and `ImplicitUsings` enable, `LangVersion` latest, `IsPackable` false, `TreatWarningsAsErrors` true, `AnalysisLevel` latest-recommended, `InvariantGlobalization` true, `PublishTrimmed` false, `PublishReadyToRun` false; `PackageReference SharpFuzz 2.3.0`; `ProjectReference` to `src/Darkraise/Darkraise.csproj`.
2. `Program.cs` (temporary, replaced in Task 5): argument `spike=<behaviour>`; under `Fuzzer.LibFuzzer.Run` on a non-empty input: `return` sniffs and decodes the input with `PngCodec` inside a catch of `FileFormatException` (real instrumented coverage), `return-thread` does the same decode on one long-lived background thread fed through a hand-off and waits for it (the oracle's shape), `throw` throws `InvalidOperationException`, `spin` loops forever, `abort` calls `Environment.FailFast`, `args` writes its argument count and arguments to stderr and returns.
3. `tools/fuzz/spike.sh <published dir> <sharpfuzz exe>`: builds the driver; copies the publish and instruments `Darkraise.dll` with prefix `Darkraise.Imaging.Codecs`, printing the sha256 of the DLL before and after; runs, each in its own `setsid` group and each followed by `pgrep -af darkraise-fuzz` (printed) and a group kill: `return` and then `return-thread`, each for 60 s with `-print_final_stats=1` and its own output corpus directory (print each run's `INITED` and final `ft:` figures); `-merge=1` of that corpus into an empty directory; `throw`; `spin` with `-timeout=5`; `abort`; and `args` with two `--target_arg` values. It prints one `SPIKE <check>: <result>` line per check and never exits non-zero on a check's result.
4. `ci.yml`: the two inputs and the four Workflow strings of Contracts; job `fuzz` with steps: checkout (`lfs: false`); `tools/ci-host-check.sh --min-free-gb 10`; `tools/ci-tool-check.sh clang python3`; a link check compiling a one-line `LLVMFuzzerTestOneInput` with `clang -fsanitize=fuzzer` that fails naming the libFuzzer runtime package of the host's clang version; `./.github/actions/setup-dotnet`; `dotnet tool install SharpFuzz.CommandLine --version 2.3.0 --tool-path "$RUNNER_TEMP/tools"`; `dotnet publish tests/Darkraise.Fuzzing/Darkraise.Fuzzing.csproj -c Release -r linux-x64 --self-contained -o "$RUNNER_TEMP/fuzz"`; when `inputs.fuzz == 'spike'`, `tools/fuzz/spike.sh "$RUNNER_TEMP/fuzz" "$RUNNER_TEMP/tools/sharpfuzz"`; `dotnet build-server shutdown || true` on `always()`. Input values reach the shell only through `env`.
5. `test_workflows.py`: `CONCURRENCY_GROUP`, `PORTABLE_SKIP` and `BENCH_REFUSAL_IF` take the Contracts strings; add `FUZZ_IF` and one assertion, in the class that pins the other job conditions, that the `fuzz` job's `if` equals it.

- [ ] **Step 4: Verify on the pool**

Commit, run the Integration check (green), then Dispatch wait with `-f fuzz=spike -f fuzz_minutes=5`, once on each pool host: the second dispatch is made while the first spike runs (the exception in Global Constraints), so it lands on the other host; record each run's runner name from `gh run view "$run" --json jobs`. When both ran on the same host, record in the table that only that host was checked; Task 10's link-check step still runs on whichever host takes a later dispatch. Write each `SPIKE` result into a `Result` column of the spec's riskiest-assumption table, with the run ids, and state the fallback taken for any failed check. When `ft:` does not grow under `return`, stop and put the engine decision on the pending list (spec table: "none: the engine decision returns to the owner"); when it grows under `return` but not under `return-thread`, stop and put the oracle's threading on the pending list.

- [ ] **Step 5: Commit**

```bash
git add tools/fuzz tests/Darkraise.Fuzzing .github/workflows/ci.yml tools/tests/test_workflows.py
git add -f docs/dforge/specs/2026-11-27-fuzz-harness-design.md
git commit -m "chore(fuzz): spike SharpFuzz and libFuzzer on the pool"
```

### Task 2: Contract sink

**Files:**
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/ContractSink.cs`
- Test: `tests/Darkraise.Tests/Imaging/Fuzzing/ContractSinkTests.cs`

**Interfaces:**
- Consumes: none
- Produces: `ContractSink` (Contracts)

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

- [ ] **Step 1: Write the failing test**

- `ContractSinkTests.cs::Rows_before_begin_is_a_violation` (unit): given a new sink and `WriteRows(0, 0, 1, rows, stride)`, asserts `Violation` is not null and contains `"before Begin"`; fails today because `ContractSink` does not exist.
- `ContractSinkTests.cs::Each_rule_is_a_violation` (unit, theory over rows): each row breaking exactly one rule and asserting `Violation` contains that rule's Contracts fragment and no other rule's fragment (so the messages are written not to quote one another's fragments). Rows start after `Begin` with an Rgba8 8 x 8 header, except the `format` and `ChooseFormat twice` rows, which start on a new sink and call `ChooseFormat` (available [Rgba8]) before any `Begin`: a second `Begin` (`Begin twice`); plane 1 (`plane`); `y` -1 (`negative row`); `rowCount` 0 (`row count`); `y` 0 with `rowCount` 9 (`height`); `y` 2 when 0 was expected (`gap`); rows 0-1 then `y` 1 (`repeat`); stride 31, below 32 row bytes (`stride`); a span of 3 x 32 + 31 bytes for `rowCount` 4 at stride 32, one short (`span`); `Begin` with Rgb8 after `ChooseFormat` returned Rgba8 (`format`); a second `ChooseFormat` call (`ChooseFormat twice`); `ChooseFormat` after `Begin` (`ChooseFormat after Begin`); fails today because the class does not exist.
- `ContractSinkTests.cs::A_correct_planar_420_decode_passes` (unit): `YCbCr420Planar8` 9 x 7 extent, each plane written top-down in one call with `PixelFormat.MinStride(plane, 9)` stride and `PlaneSize(plane, 9, 7).Height` rows, planes in the order 1, 0, 2; asserts `Violation` is null; fails today because the class does not exist.
- `ContractSinkTests.cs::Choose_format_picks_bgra_only_when_asked` (unit): `available` = [Rgba8, Bgra8]; `new ContractSink(true).ChooseFormat(Rgba8, available)` is `Bgra8`, `new ContractSink(false)` gives `Rgba8`, and with `available` = [Rgb8] the `true` sink gives `Rgb8`; fails today because the class does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — the portable build reports CS0246 for `ContractSink`.

- [ ] **Step 3: Implement**

1. `ContractSink` as Contracts states, rules from spec §3.3: plane height from `Format.PlaneSize(plane, Extent.Width, Extent.Height).Height`, row bytes from `Format.MinStride(plane, Extent.Width)`, plane count from `Format.PlaneCount`; the header's format is `ImageHeader`'s format and extent (read the type's members in `src/Darkraise/Imaging/Codecs/ImageHeader.cs`).
2. Only the first violation is kept; every later call still updates nothing and does not throw.
3. `RowsSeen` and `BeginSeen` feed the oracle's hang message.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS — the four `ContractSinkTests` pass in the portable suite.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Imaging.Testing/Fuzzing/ContractSink.cs tests/Darkraise.Tests/Imaging/Fuzzing/ContractSinkTests.cs
git commit -m "test(fuzz): add the contract sink"
```

### Task 3: Fuzz oracle

**Files:**
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs`
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs`
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs`
- Test: `tests/Darkraise.Tests/Imaging/Fuzzing/FuzzOracleTests.cs`

**Interfaces:**
- Consumes: `ContractSink` (Contracts)
- Produces: `FuzzTarget`, `FuzzBudgets`, `FuzzContext`, `FuzzVerdict`, `FuzzKind`, `FuzzOracle`, `FuzzFindingException` (Contracts)

**Depends on:** Task 2

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

Fake targets are built inline in the test file. Every figure a row does not test is 1 GiB, so each budget row exceeds exactly the figure it names; the defaults otherwise are 1 MiB request figures and a 64 MiB heap ceiling.
- `FuzzOracleTests.cs::Typed_format_errors_pass_and_everything_else_crashes` (unit, theory): a target throwing `MalformedFileException` → `Pass`; `ImageLimitExceededException` → `Pass`; `CodecFaultException("png", new IndexOutOfRangeException())` → `Crash`; `IndexOutOfRangeException`, `IOException`, `OutOfMemoryException`, `InvalidOperationException`, and `OperationCanceledException` with a token the test owns → `Crash` with `ExceptionType` the exception's full type name and a non-empty `StackTrace` (A3); fails today because `FuzzOracle` does not exist.
- `FuzzOracleTests.cs::Each_budget_figure_is_overcap` (unit, theory): a single 2 MiB `CodecBuffers.Rent` with `MaxRequest` 1 MiB → `Overcap`, message contains `MaxRequest` and no other figure name; four 512 KiB requests before `MarkIdentifyDone` with `IdentifyBudget` 1 MiB → only `IdentifyBudget`; `MarkIdentifyDone` first, then ten 512 KiB requests with `BufferBudget` 4 MiB → only `BufferBudget`; a 128 MiB `new byte[]` with `HeapCeiling` 64 MiB → only `HeapCeiling`; the 2 MiB request followed by a `MalformedFileException` → still `Overcap`; and one row with `MaxRequest` 1 MiB and `BufferBudget` 1 MiB and a single 2 MiB request → the message names `MaxRequest` before `BufferBudget` (A4); fails today because the oracle does not exist.
- `FuzzOracleTests.cs::Request_verdicts_ignore_the_pool_state` (unit): the 2 MiB-request target evaluated once on a fresh oracle, then 20 times on one oracle, gives `Overcap` with `MaxRequestBytes` 2,097,152 every time (A4); fails today because the oracle does not exist.
- `FuzzOracleTests.cs::A_sink_violation_is_contract` (unit): a target that calls `context.UseSink(false).WriteRows` before `Begin` and then returns → `Contract`, and `oracle.LastSink` is that sink; one that does so and then throws `IndexOutOfRangeException` → `Contract` with `ExceptionType` set; a target that never calls `UseSink` → `Pass` with `LastSink` null; a target calling `UseSink` twice → `Crash` with `ExceptionType` `System.InvalidOperationException`; fails today because the oracle does not exist.
- `FuzzOracleTests.cs::A_run_past_its_deadline_is_hang` (unit): a target spinning on a `volatile bool` the test sets in `finally`, deadline 200 ms → `Hang`, `StackTrace` null, message contains `identify: no` and `rows:`; a target calling `ThrowIfCancellationRequested` on the context token in a loop → `Hang`; the test's own `[Fact(Timeout = 30000)]` bounds it (A6); fails today because the oracle does not exist.
- `FuzzOracleTests.cs::Finding_exception_carries_kind_and_message` (unit): `new FuzzFindingException(verdict).Message` is `"overcap: <message>"` for an `Overcap` verdict; fails today because the type does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — CS0246 for `FuzzOracle`.

- [ ] **Step 3: Implement**

1. Records per Contracts and spec §3.1.
2. `FuzzOracle` owns one background worker thread fed through a hand-off (one input at a time); the worker installs `CodecBuffers.AcquiredForTests` (summing requests, tracking the largest, and the sum before `MarkIdentifyDone`) and reads `GC.GetAllocatedBytesForCurrentThread` around the run; `Evaluate` waits `deadline + 1 s`; a worker that does not answer is abandoned and replaced on the next call. The deadline token is a `CancellationTokenSource(deadline)`; an `OperationCanceledException` whose token is that one is `Hang`.
3. Kind by the spec's precedence: hang, contract, overcap (strict comparisons, message naming the figure and both numbers), crash, pass. `ExceptionType`/`StackTrace` set whenever the run threw.
4. `Dispose` signals the worker to exit when idle.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS — the six `FuzzOracleTests` pass; the suite count rises by them and nothing else changes.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Imaging.Testing/Fuzzing tests/Darkraise.Tests/Imaging/Fuzzing/FuzzOracleTests.cs
git commit -m "test(fuzz): add the time-bounded fuzz oracle"
```

### Task 4: png-decode and self-test targets

**Files:**
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/PngCrcRepair.cs`
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/PngDecodeTarget.cs`
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/SelfTestTargets.cs`
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTargets.cs`
- Test: `tests/Darkraise.Tests/Imaging/Fuzzing/PngCrcRepairTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/Fuzzing/PngDecodeTargetTests.cs`

**Interfaces:**
- Consumes: `FuzzTarget`, `FuzzBudgets`, `FuzzContext`, `FuzzOracle`, `ContractSink` (Contracts)
- Produces: `PngCrcRepair`, `FuzzTargets`, the target ids, the Selector byte (Contracts)

**Depends on:** Task 3

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

Inputs are built with `PngFixture` (`tests/Darkraise.Imaging.Testing/PngFixture.cs`).
- `PngCrcRepairTests.cs::Repair_edges` (unit, theory): a valid PNG comes back byte-identical; an IHDR whose CRC is corrupted comes back with the valid file's bytes; a file whose last frame is truncated keeps that frame's bytes unchanged; a frame with length `0xFFFFFFFF` is left untouched with no exception; a 19-byte input is returned unchanged (A7); fails today because `PngCrcRepair` does not exist.
- `PngDecodeTargetTests.cs::Repair_mode_reaches_the_row_loop` (integration): a valid 4 x 4 RGBA8 PNG whose IDAT data byte is changed and whose CRCs are stale, with selector 3 (repair on), evaluated by `FuzzOracle` with `ReplayDeadline`, leaves `oracle.LastSink.BeginSeen` true; with selector 0 it is `Pass` with `LastSink.BeginSeen` false (refused at the CRC) (A7); fails today because the target does not exist.
- `PngDecodeTargetTests.cs::Modes_reach_bgra_and_region` (integration): selector 4 on an RGBA8 PNG gives `LastSink.ChosenFormat` `Bgra8`; selector 3 on the same file gives `ChosenFormat` `Rgba8`; on a non-interlaced 8 x 1024 PNG, selector 5 is `Pass` with `LastSink.Header.Extent` (0, 0, 8, 1024) (the codec always reports the full image, `PngCodec.cs:100`) and `RowsSeen[0]` exactly 512 (region (0, 0, 4, 512); the decode ends after the 256-row band holding its last row, `PngCodec.cs:18`, `:109`, `:247`; an image of 256 rows or fewer shows no cut-off), while selector 3 gives `RowsSeen[0]` 1024; selector 5 on a 1 x 1 PNG gives `Header.Extent` (0, 0, 1, 1) and `RowsSeen[0]` 1 (A7); fails today because the target does not exist.
- `PngDecodeTargetTests.cs::Input_ceiling_returns_before_the_codec` (unit, theory): an empty input and an input of selector 3 plus a 1,048,577-byte file (a valid PNG padded after IEND) are each `Pass` with `LastSink` null and `MaxRequestBytes` 0; selector 3 plus a 1,048,576-byte file of the same shape reaches `Begin` (spec §3.2); fails today because the target does not exist.
- `PngDecodeTargetTests.cs::Peak_inputs_pass_within_budget` (integration, theory over interlaced and not): selector 3 and a 16,384 x 256 RGBA 16-bit PNG whose iCCP and XMP both inflate to 16,777,216 bytes, its pixel rows a repeating 4,096-byte pseudo-random pattern (fixed seed) so the file is under 1,048,576 bytes and its image data above `PngCodec`'s `rawBytes / 1032` floor (the test asserts both of the file); the verdict is `Pass` with `ExceptionType` null (the decode returned, not a typed refusal), `LastSink.RowsSeen[0]` 256, `MaxRequestBytes` exactly 33,554,432, and `IdentifyBytes`, `BufferBytes` and `HeapBytes` each at most the `png-decode` figure; the test writes the four measured numbers to its output (A4); fails today because the target does not exist.
- `PngDecodeTargetTests.cs::Registry_lists_the_six_targets` (unit): `FuzzTargets.All` ids are exactly `png-decode` and the five `self-test-*` ids; `png-decode`'s budgets equal spec §3.2's table and its `Dictionary` is `png-decode.dict`; each self-test target has 1 MiB request figures, a 16 MiB heap ceiling and `SelfTest` true (A1); fails today because the registry does not exist.
- `PngDecodeTargetTests.cs::Self_test_targets_give_their_kind` (unit, theory): `self-test-crash` → `Crash`; `self-test-overcap` → `Overcap`; `self-test-contract` → `Contract`; `self-test-hang` with a 200 ms deadline → `Hang` (its spin exits when the test calls the target's internal release seam in `finally`), and a second `self-test-hang` evaluation after the release is `Hang` again (each evaluation re-arms the spin); each on input `[1]`, and `Pass` on an empty input; `self-test-abort` is not evaluated (it ends the process); fails today because the targets do not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — CS0246 for `PngCrcRepair` and `FuzzTargets`.

- [ ] **Step 3: Implement**

1. `PngCrcRepair.Repair` per spec §3.2, with `Darkraise.IO.Crc32.Compute(type, data)` (read its signature in `src/Darkraise/IO/Crc32.cs`), unsigned length arithmetic.
2. `PngDecodeTarget`: selector handling, the 1 MiB input ceiling (the file, the input without its selector byte, over 1,048,576 bytes returns), `ByteSource.FromMemory`, `context.UseSink(mode == 1)`, `PngCodec.Sniff` / `Identify` / `MarkIdentifyDone` / `Decode` with the §3.2 limits and the mode's `DecodeRequest` (mode 2: `Region` = `new RectI(0, 0, Math.Max(1, width / 2), Math.Max(1, height / 2))`, Contracts, Selector byte). Prefixes per spec §3.2; `SourcePaths`, in this order (the files the PNG sources use, found by matching each `src/Darkraise/Imaging/Codecs/*.cs` type name against `Codecs/Png/*.cs` on 2026-11-27): `src/Darkraise/Imaging/Codecs/Png`, `src/Darkraise/Imaging/Codecs/CodecBuffers.cs`, `CodecCapabilities.cs`, `DecodeLimits.cs`, `DecodeRequest.cs`, `EncodeFrame.cs`, `EncoderOptions.cs`, `IFormatChoosingSink.cs`, `IImageCodec.cs`, `IPixelSink.cs`, `ImageFormatInfo.cs`, `ImageHeader.cs`, `ImageInfo.cs`, `ImageMetadata.cs` (named by the spec; `EncoderOptions.Metadata` is one), `MetadataSupport.cs` (each under `src/Darkraise/Imaging/Codecs/`), `src/Darkraise/Imaging/Primitives/Geometry.cs` (`SizeI`, `RectI`), `src/Darkraise/Imaging/Pixels`, `src/Darkraise/IO`, `src/Darkraise/Imaging/FileFormatException.cs`, `src/Darkraise/Imaging/ImagingException.cs`, `tests/Darkraise.Imaging.Testing/Fuzzing`. Budgets are the spec table's figures; if a measured figure exceeds one, or `MaxRequestBytes` is not 33,554,432, the table stays and the task stops (Global Constraints: pending list).
3. `SelfTestTargets` per spec §3.2; the hang target spins on an internal static flag that each evaluation sets on entry and that `internal static void ReleaseForTests()` clears (the testing project already grants `InternalsVisibleTo Darkraise.Tests`, `tests/Darkraise.Imaging.Testing/Darkraise.Imaging.Testing.csproj:18`); `self-test-contract` calls `context.UseSink(false).WriteRows` before `Begin`.
4. `FuzzTargets.All` and `Find`.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS — the seven test methods pass; the peak test's output shows four figures at or below the table.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Imaging.Testing/Fuzzing tests/Darkraise.Tests/Imaging/Fuzzing
git commit -m "test(fuzz): add the png-decode and self-test targets"
```

### Task 5: darkraise-fuzz command line and notices

**Files:**
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/FuzzCli.cs`
- Modify: `tests/Darkraise.Fuzzing/Program.cs` (replace the spike)
- Modify: `tests/Darkraise.Fuzzing/Darkraise.Fuzzing.csproj` (`ProjectReference` to `tests/Darkraise.Imaging.Testing/Darkraise.Imaging.Testing.csproj`)
- Modify: `Darkraise Framework.slnx` (add `tests/Darkraise.Fuzzing/Darkraise.Fuzzing.csproj`)
- Modify: `THIRD-PARTY-NOTICES.md`
- Test: `tests/Darkraise.Tests/Imaging/Fuzzing/FuzzCliTests.cs`
- Test: `tools/tests/test_fuzz_run.py` (create; dependency guard)

**Interfaces:**
- Consumes: `FuzzTargets`, `FuzzOracle`, `FuzzVerdict` (Contracts)
- Produces: `FuzzCli`, `darkraise-fuzz` verbs, `list` and verdict JSON (Contracts)

**Depends on:** Task 4

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `FuzzCliTests.cs::List_prints_every_target` (unit): `FuzzCli.Main(["list"], …)` returns 0 and stdout parses as a JSON array of six objects whose `id`, `instrumentPrefixes`, `sourcePaths`, `budgets.maxRequest`, `budgets.identifyBudget`, `budgets.bufferBudget`, `budgets.heapCeiling`, `dictionary` and `selfTest` equal `FuzzTargets.All` (A1); fails today because `FuzzCli` does not exist.
- `FuzzCliTests.cs::Replay_prints_one_verdict_and_exits_by_kind` (unit, theory): a valid PNG file with selector 3 → exit 0, one stdout line with `"kind":"pass"` and every verdict field of Contracts; `self-test-crash` on a file holding `[1]` → exit 1, `"kind":"crash"`; no file argument → exit 2; target `nope` → exit 2 (A8); fails today because `FuzzCli` does not exist.
- `FuzzCliTests.cs::Run_forms_select_the_campaign` (unit): `run=png-decode` and `run png-decode` each call the `runCampaign` delegate with `png-decode` and return 0; `run=nope` returns 2 without calling it (A8); fails today because `FuzzCli` does not exist.
- `tools/tests/test_fuzz_run.py::DependencyTests::test_sharpfuzz_only_in_the_fuzz_project` (unit): parses every `*.csproj` under `src/` and `tests/`; asserts `src/Darkraise/Darkraise.csproj` and `tests/Darkraise.Imaging.Testing/Darkraise.Imaging.Testing.csproj` have no `PackageReference`, `SharpFuzz` appears only in `tests/Darkraise.Fuzzing/Darkraise.Fuzzing.csproj` with `Version="2.3.0"`, `THIRD-PARTY-NOTICES.md` names `SharpFuzz` and `libfuzzer-dotnet`, and the first 15 lines of `tools/fuzz/libfuzzer-dotnet.cc` contain `github.com/Metalnem/libfuzzer-dotnet` and a 40-hex commit (A18); fails today because the notices do not name them.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the tests, then the Integration check.
Expected: FAIL — CS0246 for `FuzzCli`, and `test_sharpfuzz_only_in_the_fuzz_project` fails on the notices.

- [ ] **Step 3: Implement**

1. `FuzzCli.Main` per Contracts; JSON by `Utf8JsonWriter`; `replay` reads the file and evaluates it with `FuzzOracle.ReplayDeadline`.
2. The `ProjectReference` to the testing project (Contracts, `darkraise-fuzz`). `Program.Main` forwards to `FuzzCli.Main` with `Console.Out`, `Console.Error` and a campaign delegate that creates one `FuzzOracle` and calls `Fuzzer.LibFuzzer.Run` with a span action evaluating the target at `RunDeadline` and throwing `FuzzFindingException` on a non-pass verdict. The spike behaviours are removed.
3. The solution entry and the two `THIRD-PARTY-NOTICES.md` entries (SharpFuzz with dnlib, libfuzzer-dotnet at its pinned commit), in the file's existing entry format.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS — `FuzzCliTests` and `DependencyTests` pass; the solution build compiles `darkraise-fuzz`.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Imaging.Testing/Fuzzing/FuzzCli.cs tests/Darkraise.Fuzzing "Darkraise Framework.slnx" THIRD-PARTY-NOTICES.md tests/Darkraise.Tests/Imaging/Fuzzing/FuzzCliTests.cs tools/tests/test_fuzz_run.py
git commit -m "feat(fuzz): add the darkraise-fuzz command line"
```

### Task 6: Store and replay theory

**Files:**
- Create: `tests/assets/verification/fuzz/png-decode/corpus/.gitkeep`
- Create: `tests/assets/verification/fuzz/png-decode/repros/.gitkeep`
- Create: `tests/assets/verification/fuzz/png-decode/png-decode.dict`
- Create: `tests/assets/verification/fuzz/png-decode/campaigns.jsonl` (empty)
- Modify: `tests/assets/verification/register.json`
- Modify: `.gitattributes`
- Test: `tests/Darkraise.Tests/Imaging/Fuzzing/FuzzReplayTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/Fuzzing/FuzzStoreTests.cs`

**Interfaces:**
- Consumes: `FuzzTargets`, `FuzzOracle` (Contracts)
- Produces: Store, register asset `fuzz.png-decode` (Contracts)

**Depends on:** Task 4

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `FuzzStoreTests.cs::Every_target_has_its_store` (unit): for each non-self-test target, `VerificationAssets.Path("fuzz/<id>")` has `corpus/`, `repros/`, the target's dictionary and `campaigns.jsonl`; every `SourcePaths` entry exists from the repository root; the corpus totals at most 8,388,608 bytes; `register.json` holds `fuzz.<id>` with `kind` `corpus`, `requirementIds` [`R3`, `R11`], `owningDoc` `fuzz/README.md`, `pathGlob` `fuzz/<id>/**`, `storage` `git`, `gate` `commit` (A19); fails today because the store does not exist.
- `FuzzStoreTests.cs::Store_guard_rejects_a_missing_part` (unit, theory): `CheckStore` run against a complete temporary store and repository root reports nothing; each row then breaks one part and asserts the single reported problem contains its fragment: no `<id>` directory (`directory`), no `corpus/` (`corpus/`), no `repros/` (`repros/`), no dictionary file (`dictionary`), the asset id absent from `registeredAssetIds` (`register asset`), a `SourcePaths` entry that does not exist under the repository root (`source path`), a corpus of 8,388,609 bytes (`8 MiB`) (A19); fails today because the check does not exist.
- `FuzzReplayTests.cs::Committed_inputs_pass` (integration, `[Trait("Category", "Fuzz")]`, theory): one row `<target>/<corpus|repros>/<file>` per committed non-dotfile; each evaluated with `FuzzOracle.TheoryDeadline` is `Pass`, the failure message carrying the verdict's kind, message and stack; a target with no committed input yields one row skipped with `no committed inputs` (A2, A9); fails today because the store and the test do not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the tests, then the Integration check.
Expected: FAIL — the store tests fail on the missing `fuzz/png-decode` directory.

- [ ] **Step 3: Implement**

1. The store files; `png-decode.dict` in libFuzzer dictionary syntax: the PNG signature as `"\x89PNG\x0D\x0A\x1A\x0A"` and one `"<type>"` line per chunk type of the PNG specification's chunk table (IHDR, PLTE, IDAT, IEND, tRNS, cHRM, gAMA, iCCP, sBIT, sRGB, cICP, mDCv, cLLI, tEXt, zTXt, iTXt, bKGD, hIST, pHYs, sPLT, eXIf, tIME, acTL, fcTL, fdAT).
2. The register asset per spec §3.6; `.gitattributes`: `tests/assets/verification/fuzz/*/corpus/** -text`, `tests/assets/verification/fuzz/*/repros/** -text`, `tests/assets/verification/fuzz/*/campaigns.jsonl merge=union`.
3. The store check as `internal static IReadOnlyList<string> CheckStore(string storeRoot, string repositoryRoot, IReadOnlyCollection<string> registeredAssetIds, FuzzTarget target)` in `FuzzStoreTests.cs`, one problem string per broken part with the fragments of Step 1; `Every_target_has_its_store` calls it on the real store and asserts it reports nothing, then checks the asset's fields. The replay theory's data from the store directories.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS — the store tests pass and `Committed_inputs_pass` shows one skipped row for `png-decode`.

- [ ] **Step 5: Commit**

```bash
git add tests/assets/verification/fuzz tests/assets/verification/register.json .gitattributes tests/Darkraise.Tests/Imaging/Fuzzing
git commit -m "test(fuzz): add the fuzz store and replay theory"
```

### Task 7: run.py campaign and report

**Files:**
- Create: `tools/fuzz/run.py`
- Test: `tools/tests/test_fuzz_run.py`

**Interfaces:**
- Consumes: Driver, `darkraise-fuzz` verbs and `list` JSON (Contracts)
- Produces: `run.py` CLI, Report and ledger (Contracts)

**Depends on:** Task 5

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

Fakes: a fake `darkraise-fuzz` (Python script printing `list` JSON), a fake driver and a fake `sharpfuzz` written to a temporary directory, recording their argv and environment to files and printing canned libFuzzer output.
- `test_fuzz_run.py::CampaignCommandTests::test_libfuzzer_arguments` (unit): for `png-decode` with `--minutes 2`, the recorded driver argv holds exactly one `--target_arg=run=png-decode`, `-timeout=10`, `-max_len=1048576`, `-max_total_time=120`, `-print_final_stats=1`, `-artifact_prefix=<out work>/findings/`, `-dict=` the store dictionary, then the empty `new` directory, the committed corpus and the seeds directory in that order; the environment has `DOTNET_GCHeapHardLimit=0x40000000` (A11); fails today because `run.py` does not exist.
- `test_fuzz_run.py::CampaignCommandTests::test_seeds_carry_selectors` (unit): a `--seeds` directory with one file `a.png` yields three seed files whose first bytes are 3, 4 and 5 and whose rest is `a.png` (A11); fails today because `run.py` does not exist.
- `test_fuzz_run.py::CampaignCommandTests::test_self_test_gets_no_corpus_or_dict` (unit): for `self-test-crash` the argv has only the `new` directory and no `-dict=` (A11); fails today.
- `test_fuzz_run.py::CampaignCommandTests::test_instrumentation_checks` (unit, subTests): the fake `sharpfuzz` receives `Darkraise.dll` then the three prefixes; exiting 1, or leaving the DLL byte-identical, makes `run.py` exit 2 with a message naming `sharpfuzz` and start no campaign (A11); fails today.
- `test_fuzz_run.py::CampaignCommandTests::test_validation` (unit, subTests): `--minutes 0`, `301` and `1.5`, and target `nope` (absent from `list`), each exit 2 before the driver is built (A10); fails today.
- `test_fuzz_run.py::ReportTests::test_report_fields` (unit): from canned output with `#2 INITED cov: 10 ft: 40 corp: 3/1Kb` and `Done 500 runs in 120 second(s)` and a final `ft: 95`, the report has every spec §3.5 field, `featuresInit` 40, `featuresFinal` 95, `libFuzzerSeconds` 120, `seconds` from the monotonic clock (patched), `workers` 1, `codeHash` as Contracts define it, computed by the test independently with `hashlib` over a temporary git repository (`git init`, two `sourcePaths` files committed) passed as `--repo`; the ledger line has `cpuSeconds` = `seconds`, `host` without a hostname, and is null after the test modifies one of those files in the temporary repository's working tree (A13); fails today.
- `test_fuzz_run.py::ReportTests::test_summary` (unit): `--summary` gets a Markdown table with target, seconds, execs, features init and final, and findings; fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the tests, then the Integration check.
Expected: FAIL — the Python tests step fails on the missing module.

- [ ] **Step 3: Implement**

1. `run.py --tools` and the campaign path, steps 1-5 and 7 of spec §3.4 (validation, driver build, instrumentation with its two checks, seeds, the campaign command, output parsing, report, ledger line, summary); module-level functions the tests import, an `if __name__ == "__main__":` guard, standard library only.
2. Leave classification, merge and process-group control to Task 8: in this task each finding file is listed in `findings` with `kind` null and the campaign process runs without a session of its own.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS — the seven tests pass in the Python tools step.

- [ ] **Step 5: Commit**

```bash
git add tools/fuzz/run.py tools/tests/test_fuzz_run.py
git commit -m "feat(fuzz): add the campaign orchestrator"
```

### Task 8: run.py classification, merge and process control

**Files:**
- Modify: `tools/fuzz/run.py`
- Test: `tools/tests/test_fuzz_run.py`

**Interfaces:**
- Consumes: `run.py` CLI, Report and ledger, `darkraise-fuzz` verdict JSON (Contracts)
- Produces: finding classification, `mergeError`, cancellation behaviour (Contracts, Report and ledger)

**Depends on:** Task 7

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `test_fuzz_run.py::ClassifyTests::test_kinds` (unit, subTests): with the fake `darkraise-fuzz replay` answering by file name: `crash-a` replay exit 1 `overcap` → finding `kind` `overcap`, `artifactKind` `crash`; `timeout-b` replay exit 1 `hang` → `hang`/`timeout`; `crash-c` replay exit 0 → `unconfirmed` with the log's last exception line; `crash-d` replay killed by SIGABRT → `crash` with message naming the signal and the last 40 stderr lines as `stackTrace`; `slow-unit-e` replay exit 0 → listed in `slowUnits`, not a finding; one replay process per file under `DOTNET_GCHeapHardLimit=0x40000000`; any finding makes the exit 1 (A10, A12); fails today because classification is not implemented.
- `test_fuzz_run.py::MergeTests::test_merge_after_report` (unit): the merge argv is the driver with `--target_arg=run=<target>`, `-timeout=10`, `-merge=1`, an empty `corpus` directory, then `new`, the committed corpus and the seeds; the report is written before the merge; a merge exit 1 sets `mergeError`, `corpusOut` null, keeps `ledger`, and exits 2 (A13); fails today.
- `test_fuzz_run.py::ProcessTests::test_groups_and_cancellation` (unit): a fake driver that starts a sleeping child and exits leaves no process of its group after `run.py` returns (checked with `os.killpg(pgid, 0)` raising `ProcessLookupError`); a SIGTERM sent to `run.py` while the fake campaign sleeps writes a report with `cancelled` true and `ledger` null and exits 2 (A14); a fake driver exiting 1 with no finding and no `Done` line exits 2 with `ledger` null (A14); fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the tests, then the Integration check.
Expected: FAIL — the three new test classes fail.

- [ ] **Step 3: Implement**

1. Step 6 of spec §3.4 (classification) and step 8 (merge, 30-minute bound), in that order after the report is written, the report rewritten after the merge.
2. Every child through `subprocess.Popen(..., start_new_session=True)`; after exit or timeout, SIGTERM then (after 5 s) SIGKILL to the group; a SIGTERM/SIGINT handler that stops the running group, writes the cancelled report and exits 2.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS — the Python tools step passes with the new classes.

- [ ] **Step 5: Commit**

```bash
git add tools/fuzz/run.py tools/tests/test_fuzz_run.py
git commit -m "feat(fuzz): classify findings and minimise the corpus"
```

### Task 9: run.py take

**Files:**
- Modify: `tools/fuzz/run.py`
- Test: `tools/tests/test_fuzz_run.py`

**Interfaces:**
- Consumes: Report and ledger, Store (Contracts)
- Produces: `run.py take` (Contracts)

**Depends on:** Task 8

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `test_fuzz_run.py::TakeTests::test_take` (unit, subTests over a temporary store): a report with a ledger line appends exactly that line to `campaigns.jsonl` and exits 0; the same report again exits 2 naming the duplicate `runId` and leaves the file unchanged; a report with `cancelled` true, one for `self-test-crash`, and one with `ledger` null each exit 2 with no write; `--repros` copies `findings/crash-x` to `repros/crash-<first 12 hex of its sha256>`, and without `--repros` nothing is copied; an artifact `corpus/` of 1 KiB replaces the store's `corpus/` (its `.gitkeep` kept), one of 8,388,609 bytes is left out with a message saying so (A15); fails today because `take` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — `TakeTests` fails.

- [ ] **Step 3: Implement**

1. The `take` sub-command per spec §3.4 and Contracts, with `--store` defaulting to `tests/assets/verification/fuzz`.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tools/fuzz/run.py tools/tests/test_fuzz_run.py
git commit -m "feat(fuzz): take a campaign back into the store"
```

### Task 10: Fuzz CI job

**Files:**
- Modify: `.github/workflows/ci.yml` (the `fuzz` job's real steps)
- Modify: `tools/tests/test_workflows.py`
- Delete: `tools/fuzz/spike.sh`

**Interfaces:**
- Consumes: `run.py` CLI, Workflow strings, Driver (Contracts)
- Produces: the `fuzz` job and artifact `fuzz-<target>` (Contracts)

**Depends on:** Task 8

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `test_workflows.py::FuzzJobTests::test_fuzz_job` (unit, a new class beside the existing ones, using the file's `read` helper): the `fuzz` job has the Contracts `if`, `runs-on` and `timeout-minutes: 360`; its first step refuses `windows`, `macos`, `corpus`, `references` and `bench`, checks `fuzz` against `^[a-z0-9-]+$` and `fuzz_minutes` as an integer in 1-300, with both inputs reaching the script only through `env` (no `${{ inputs.` inside a `run:` block); a step runs `tools/ci-tool-check.sh $(python3 tools/fuzz/run.py --tools)`; the step list holds, in order, the link check, the LFS fetch with `--asset conformance.png`, the SharpFuzz tool install at `2.3.0`, the publish of `tests/Darkraise.Fuzzing/Darkraise.Fuzzing.csproj` `-c Release -r linux-x64 --self-contained`, `python3 tools/fuzz/run.py` with `--seeds` naming the PngSuite cases directory, an `actions/upload-artifact@v4` step named for `fuzz-${{ inputs.fuzz }}` with `if: always()` and `retention-days: 90`, and an `always()` process check that fails when `pgrep -f darkraise-fuzz` finds a process; no step names `spike.sh` (A10); fails today because the job still runs the spike.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — `test_fuzz_job` fails.

- [ ] **Step 3: Implement**

1. The job's steps per spec §3.7, the LFS fetch copied from the bench job's step with `--asset conformance.png`, the seeds directory `tests/assets/verification/conformance/png/cases`.
2. Delete `tools/fuzz/spike.sh`.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS — the workflow tests pass and the push run is green.

- [ ] **Step 5: Commit**

```bash
git add .github/workflows/ci.yml tools/tests/test_workflows.py tools/fuzz
git commit -m "chore(fuzz): run fuzz campaigns from a dispatch"
```

### Task 11: Self-test campaigns on the pool and README

**Files:**
- Create: `tests/assets/verification/fuzz/README.md`
- Modify: any file a failing dispatch shows wrong, with the test that pins the fix (both named in the fix commit)

**Interfaces:**
- Consumes: the `fuzz` job, `run.py take`, Dispatch wait (Contracts)
- Produces: none

**Depends on:** Task 10

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: No new test, because A16 and A20 are demo statements read from pool runs and the README, which no script reads**

- [ ] **Step 2: Dispatch each self-test target**

Dispatch wait, one at a time, with `-f fuzz_minutes=2` and `fuzz` each of `self-test-crash`, `self-test-hang`, `self-test-overcap`, `self-test-contract`, `self-test-abort`. Each run is red by design: download its `fuzz-<target>` artifact and confirm `fuzz-report.json` has exactly one finding, of kind `crash`, `hang`, `overcap`, `contract`, and `crash` with an abort signal in its message respectively, `ledger` null, and that the final process-check step passed (A16). A run that differs is a bug: find its cause (dforge:systematic-debugging), add or extend a test that fails for it in `tools/tests/test_fuzz_run.py`, `tools/tests/test_workflows.py` or `tests/Darkraise.Tests/Imaging/Fuzzing/` and push it red, then push the fix green (dforge:test-driven-development), and repeat that dispatch.

- [ ] **Step 3: Write the README**

`tests/assets/verification/fuzz/README.md` per spec A20: layout, verdict kinds and precedence, adding a target (checksum repair included, `SourcePaths`, a register asset), running a campaign and its pool cost, `run.py take`, triaging an `unconfirmed` finding (rerun `replay`, then a campaign seeded with the file alone), what a process-fatal repro does to the test run, the ledger fields and R3's summing rule.

- [ ] **Step 4: Verify**

Run: commit, then the Integration check.
Expected: PASS — the push run is green; the five self-test reports read back as Step 2 says, their run ids written into the commit message.

- [ ] **Step 5: Commit**

```bash
git add tests/assets/verification/fuzz/README.md
git commit -m "docs(fuzz): document the fuzz store and campaigns"
```

### Task 12: Proving campaign

**Files:**
- Modify: `tests/assets/verification/fuzz/png-decode/campaigns.jsonl`, `tests/assets/verification/fuzz/png-decode/corpus/` (through `run.py take`)
- Modify: `src/Darkraise/Imaging/Codecs/Png/`, `tests/Darkraise.Tests/Imaging/Codecs/Png/PngCodecDecodeTests.cs` and `tests/assets/verification/fuzz/png-decode/repros/` only when the campaign finds a decoder bug (spec Decision 6)

**Interfaces:**
- Consumes: the `fuzz` job, `run.py take`, Dispatch wait (Contracts)
- Produces: none

**Items:** 1

**Depends on:** Task 11

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Covered by Task 6's test `Committed_inputs_pass`**

The fault it catches: a corpus or repro file `run.py take` brings in that does not replay as `pass`, or a decoder fix that does not fix its repro.

- [ ] **Step 2: Run the campaign**

Dispatch wait with `-f fuzz=png-decode -f fuzz_minutes=60`; download `fuzz-png-decode`. Confirm no finding on any seed (the campaign passed `INITED`), `seconds` at least 3,300, `featuresFinal` above `featuresInit`, and a green run (A17).

- [ ] **Step 3: On a finding**

When the report holds a finding: `run.py take <artifact> --repros` into the working tree, uncommitted; find the cause through dforge:systematic-debugging; write a unit test in `PngCodecDecodeTests.cs` that decodes the finding's bytes (inline or from a test fixture, not the `repros/` file) and fails for the fault, and push it red; then commit the decoder fix in `src/Darkraise/Imaging/Codecs/Png/` together with the `repros/` file (spec §3.6: a repro is committed in the same commit as its fix) and push green, and dispatch again until one campaign of 60 minutes ends without a finding. An `unconfirmed` finding is triaged as the README says before any code changes.

- [ ] **Step 4: Take the clean campaign**

`python3 tools/fuzz/run.py take <artifact dir>`: the ledger line is appended and the minimised corpus replaces `corpus/` when it is under 8 MiB and holds files the committed corpus does not. Commit, then the Integration check.
Expected: PASS — `Committed_inputs_pass` has one passing row per committed corpus file; `campaigns.jsonl` has the campaign's line.

- [ ] **Step 5: Commit**

```bash
git add tests/assets/verification/fuzz/png-decode
git commit -m "test(fuzz): commit the first png-decode campaign"
```
