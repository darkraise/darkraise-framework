# Fuzz harness — design

**Written 2026-11-27.** M1 epic #5 of the portable media stack
(`docs/dforge/specs/2026-11-24-portable-media-stack-design.md`, R11; R2 and R3 define what a campaign checks).
darkraise-framework at `8c65b17e`.

**Execution strategy:** sequential — inline execution; one plan on `feat/fuzz-harness`, each task verified by a push.

**Depth:** full — new-subsystem

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-11-27).

1. **Process.** "Full dforge flow (Recommended)".
2. **Engine (the approach).** Asked: SharpFuzz + libFuzzer, SharpFuzz + AFL++, or a home-grown managed mutator with
   no coverage feedback (the do-less option). Answer: **"SharpFuzz + libFuzzer (Recommended)"**: a new `net10.0` tool
   project references SharpFuzz (MIT), instruments a copy of `Darkraise.dll` limited to the target's namespaces, and
   runs under libFuzzer through the libfuzzer-dotnet driver built on the pool with clang. JIT, not NativeAOT. No
   dependency reaches core.
3. **Where corpora and repros live.** Asked: committed seeds with artifact output, a pool host cache, or Git LFS.
   Answer: **"Repo seeds + artifact out (Recommended)"**: each target's corpus and crash repros are committed in plain
   git; a campaign uploads its minimised corpus and its findings as a CI artifact; a session commits them; every push
   replays every committed file in the portable suite.
4. **M1's targets.** Asked: PNG decode only, PNG/BMP/GIF decode, or PNG decode plus identify. Answer: **"PNG decode
   only (Recommended)"**: one target, `png-decode`; BMP and GIF targets are their epics' (one registration plus seeds).
5. **Campaigns.** Asked: dispatch with a 1-hour proof, dispatch with a 10-minute proof, or dispatch plus nightly.
   Answer: **"Dispatch, 1 h proof (Recommended)"**: `ci.yml` dispatch inputs `fuzz=<target>` and `fuzz_minutes`
   (default 60); the job runs alone on the pool, like `bench`, and fails on any finding; R3's 24 CPU-hours are repeated
   dispatches that a committed ledger adds up.
6. **A17 at the spec review: a real decoder bug found by the proving campaign.** Asked: fix it in this branch, or
   defer it to M2's PNG epic. Answer: **"Fix it in this branch (Recommended)"**: the repro is committed with the fix,
   and a second 1-hour dispatch shows the 55 clean minutes.
7. **What resets a target's R3 hours (Fable round 1, undecided).** Asked: narrow source paths, the whole `Codecs`
   tree, or let M13 decide. Answer: **"Narrow paths (Recommended)"**: `SourcePaths` name the codec's own directory,
   the shared files it uses one by one, `Pixels`, `IO` and the fuzz target code (§3.2).
8. **Approval.** Answer: **"Approve and run unattended"** (2026-11-27).

Early CI: none

Finish: merge

Worktree: worktree

Design choices made without a question, for the critic and Fable to check:

- **Targets, the oracle and the command-line logic live in `tests/Darkraise.Imaging.Testing`**, which references only
  core and already sees its internals (`src/Darkraise/Darkraise.csproj:23`), so the portable suite tests and replays
  them without SharpFuzz. The fuzz executable's `Main` only forwards to them and wraps `run` in SharpFuzz's libFuzzer
  entry point.
- **Targets call the codec, not the registry.** `CodecRegistry` wraps an unexpected exception in
  `CodecFaultException`, itself a `FileFormatException` (`src/Darkraise/Imaging/Codecs/CodecRegistry.cs:307`), which
  would hide exactly what R2 forbids. The oracle still counts a `CodecFaultException` as a crash, as a guard for a
  future target that goes through a registry or a wrapping sink, and as `ConformanceRunner` does.
- **Over-cap is counted deterministically** through the `CodecBuffers.AcquiredForTests` hook
  (`src/Darkraise/Imaging/Codecs/CodecBuffers.cs:9`): the largest single request, and the sums of requests, against
  figures derived from the codec's source under the target's limits. A coarser GC-measured ceiling catches a runaway
  allocation outside `CodecBuffers`. libFuzzer's `-rss_limit_mb` sees only the driver process, not the .NET child.
- **The oracle is time-bounded**: each input runs on a worker thread with a deadline whose token is cancelled when it
  passes, and an input that does not finish is a `hang` verdict, so a regressed hang repro fails its own test row.
- **A format with checksums repairs them in the target**, so mutations reach the code past the checksum; `png-decode`
  rewrites chunk CRCs in its repair modes.
- **The child runs under `DOTNET_GCHeapHardLimit` of 1 GiB**, so a runaway allocation ends as
  `OutOfMemoryException` (a crash under R2) instead of swapping the pool host.
- **One worker per campaign.** CPU-hours equal wall-hours; a later epic can add `-jobs`/`-workers` once one worker is
  trusted. The ledger records `workers` so that change does not reinterpret old lines.
- **Self-test targets** prove each detector end to end on the pool, and are excluded from the ledger and the store.
- **The driver is vendored unpatched**, not downloaded: `tools/fuzz/libfuzzer-dotnet.cc` at a pinned upstream commit,
  with an origin header per constraint §5.2 (origin, commit, licence, the attestation line).

## 1. Purpose and scope

R11: "A fuzz harness runs any decoder target on the ghr pool and keeps a corpus and crash repro per target." M1's exit
needs it to run one sample target. This epic delivers the harness, the `png-decode` target, the self-test targets,
the committed corpus and repro store, the replay theory, the dispatch job and one 1-hour proving campaign.

Not in scope: R3's 24-CPU-hour campaigns (each codec epic's, closed by M13), parallel workers, a nightly schedule,
targets other than `png-decode`, fuzzing encoders, and Windows or macOS campaigns.

## 2. Components

| Unit | Where | Purpose |
|---|---|---|
| Targets, oracle, CLI logic | `tests/Darkraise.Imaging.Testing/Fuzzing/` | `FuzzTarget`, `FuzzTargets`, `FuzzOracle`, `FuzzVerdict`, `ContractSink`, `PngCrcRepair`, `FuzzCli` (`list`, `replay`, argument parsing) |
| Fuzz executable | `tests/Darkraise.Fuzzing/` (assembly `darkraise-fuzz`, `net10.0`, JIT; in `Darkraise Framework.slnx`) | `Main` forwards to `FuzzCli`, and runs `run=<target>` under `Fuzzer.LibFuzzer.Run` |
| Driver | `tools/fuzz/libfuzzer-dotnet.cc` | libfuzzer-dotnet, vendored unpatched at a pinned commit, built with `clang -fsanitize=fuzzer` |
| Orchestrator | `tools/fuzz/run.py` | `--tools`, campaign (build, instrument, run, minimise, classify, report), `take` |
| Store | `tests/assets/verification/fuzz/<target>/` | `corpus/`, `repros/`, `<target>.dict`, `campaigns.jsonl`; `fuzz/README.md` |
| Tests | `tests/Darkraise.Tests/Imaging/Fuzzing/` | oracle, sink, repair and CLI tests; `FuzzReplayTests`; `FuzzStoreTests` |
| CI job | `.github/workflows/ci.yml` job `fuzz` | dispatch inputs `fuzz` and `fuzz_minutes`; runs alone on the pool |
| Python tests | `tools/tests/test_fuzz_run.py`, `tools/tests/test_workflows.py` | `run.py` on fakes; the workflow's pinned strings |

## 3. Design

### 3.1 Target contract and oracle

```csharp
public sealed record FuzzTarget(
    string Id,                                // "png-decode"
    IReadOnlyList<string> InstrumentPrefixes, // namespaces sharpfuzz instruments
    IReadOnlyList<string> SourcePaths,        // repository-relative files and directories whose ids make the code hash
    FuzzBudgets Budgets,
    string? Dictionary,                       // file name in the target's store, or null
    bool SelfTest,                            // no store, no ledger, not replayed per push
    Action<ReadOnlyMemory<byte>, FuzzContext> Run);

public sealed record FuzzBudgets(
    long MaxRequest,     // the largest single CodecBuffers request
    long IdentifyBudget, // the sum of requests before MarkIdentifyDone
    long BufferBudget,   // the sum of every request in the run
    long HeapCeiling);   // GC-measured bytes allocated on the oracle's thread
```

`FuzzContext` carries the run's `ContractSink`, its `CancellationToken` and `MarkIdentifyDone()`, which the target
calls between `Identify` and `Decode`. The `CodecBuffers` hook is thread-static, so a target decodes on the thread the
oracle runs it on.

`FuzzOracle.Evaluate(FuzzTarget, ReadOnlyMemory<byte>, TimeSpan deadline)` returns a `FuzzVerdict`: `Kind` (`pass`,
`crash`, `hang`, `overcap`, `contract`), `Message`, `ExceptionType` and `StackTrace` (whenever the run threw,
whatever the kind; null for a `hang`), `MaxRequestBytes`, `IdentifyBytes`, `BufferBytes`, `HeapBytes`, `Elapsed`. It
hands the input to a worker thread that installs the hook's counter, reads `GC.GetAllocatedBytesForCurrentThread`,
runs the target with a token cancelled at the deadline, and records the outcome; the caller waits for it with the
deadline plus one second. Under `run` one worker thread serves every input (so its buffer-pool cache survives) and
is replaced only after a hang; `replay` and the tests use the same path. The kind, in this order of precedence:

1. `hang`: the worker did not finish by the wait, or the run threw `OperationCanceledException` for the deadline's
   token. A worker that never finishes is abandoned (it is a background thread). The message is the last known state:
   whether `MarkIdentifyDone` was reached, the rows the sink has seen per plane, and the bytes requested so far.
2. `contract`: the sink saw a violation (§3.3).
3. `overcap`: a single request was greater than `MaxRequest`, the requests before `MarkIdentifyDone` summed to more
   than `IdentifyBudget`, all requests summed to more than `BufferBudget`, or the GC-measured bytes were more than
   `HeapCeiling` (each a strict comparison); the message names which. The
   first three count requests, not pool behaviour, so they give the same verdict in a campaign, a fresh replay and a
   warm test process. The heap ceiling sits above twice `BufferBudget`, so a cold pool's power-of-two rounding cannot
   reach it; it is the runaway check.
4. `crash`: any exception other than a `FileFormatException` that is not a `CodecFaultException`, including
   `IOException`, `OutOfMemoryException` and an `OperationCanceledException` not raised for the deadline.
5. `pass`: the run returned, or threw a `FileFormatException` that is not a `CodecFaultException`.

Deadlines: 20 s under `run` (above libFuzzer's `-timeout=10`, so libFuzzer reports a hang first, and the detector if
`-timeout` does not work through the driver), 10 s under `replay` (R3's figure), 60 s in the per-push theory (Debug
builds on shared runners). Under `run`, a verdict other than `pass` is thrown as `FuzzFindingException` (kind and
message in its text) so the child exits non-zero and libFuzzer records the input.

`FuzzCli`: `list` prints every target as one JSON array; `replay <target> <file>` evaluates one file and prints one
JSON verdict line, exiting 0 on `pass`, 1 on any other kind, 2 on bad usage or an unknown target; `run=<target>` (one
argument, as the driver passes it) and `run <target>` (by hand) select the campaign mode. A process-fatal failure
(stack overflow, `Environment.FailFast`, a fault in unsafe code) cannot be caught in-process; it ends the process, and
`run.py` classifies it from the exit status (§3.4).

### 3.2 `png-decode`

**Input.** The first byte is a selector and the rest is the file, so libFuzzer can steer both and a repro replays the
same way. `mode = selector % 3`: 0 decodes in the native format; 1 lets the sink choose a format (§3.3), and it picks a
BGRA format when the codec offers one, reaching `PngCodec`'s BGRA unpack path (`PngCodec.cs:230`); 2 decodes the
region of the top-left quarter of the size `Identify` reported, at least 1 x 1, reaching the region's last-row
cut-off. `repair = (selector / 3) % 2`: with repair on, `PngCrcRepair` walks the chunk frames from byte 8 by their
length fields, as `PngChunkReader.Read` does, and rewrites each frame's 4-byte CRC over its type and data with core's
internal `Darkraise.IO.Crc32.Compute`, the call the reader makes. It stops when fewer than 12 bytes remain or when the
unsigned length is greater than the remaining bytes minus 12 (the reader's two conditions; a length of 0x80000000 or
more is compared unsigned), never reads past the input and never throws. With repair off the file goes to the codec
unchanged. Without repair a mutation inside IHDR, PLTE or IDAT
fails its CRC (`PngChunkReader.cs:172-178`, `PngCodec.cs:90`) and never reaches unfiltering, unpacking or the Adam7
scatter. An empty input, or a file over 1,048,576 bytes (libfuzzer-dotnet's input ceiling), returns. `run.py` turns
each raw seed file (the PngSuite cases) into three seeds by prepending the selector bytes 3, 4 and 5 (modes 0, 1 and 2,
repair on); committed corpus files are already target inputs, and the repair runs in the target on every evaluation,
so a file replays the same way under `run`, `replay` and the theory.

**Run.** `PngCodec.Sniff`; when it matches, `Identify`, `MarkIdentifyDone`, then `Decode` of frame 0, over a memory
`IByteSource`, under these limits (`MaxInputBytes` is not among them: only the registry reads it,
`CodecRegistry.cs:236`, so the target enforces the input ceiling itself):

| Limit | Value |
|---|---|
| `MaxWidth`, `MaxHeight` | 16,384 |
| `MaxPixels` | 4,194,304 |
| `MaxFrames` | 1 |
| `MaxDecompressedBytes` | 67,108,864 (64 MiB) |
| `MaxNestingDepth` | default |

**Budgets**, as sums of requests, from the source. `PngChunkReader.Read` runs in `Identify` and again in `Decode`
(`PngCodec.cs:65`, `:78`). Each read can inflate iCCP and XMP, each up to `MaxMetadataBytes` (16 MiB, a cap per item,
`PngChunkReader.cs:201-219`), and one inflate requests about 47.9 MiB (scratch, growth by doubling to 16 MiB, and the
final copy, `PngChunkReader.cs:385-413`), plus chunk payloads and CRC slices, at most the input's 1 MiB per read
(`PngChunkReader.cs:172`, `:251`, `:270`): at most about 98 MiB per read. Decode's pixel buffers add the band (stride times at
most 256 rows: at most 32 MiB at RGBA 16-bit under `MaxPixels`, `PngCodec.cs:277`), the interlaced even-row buffer (at
most about 16.1 MiB, an odd height rounding up, `PngCodec.cs:328`) and row buffers under 1 MiB: about 48.5 MiB. A run requests at most about 244.5 MiB in total.
The two sums take a 25 % margin, rounded up; `MaxRequest` is exact by arithmetic from the limits (8 bytes per pixel x
16,384 x 256 rows), with no margin:

| Figure | Bytes |
|---|---|
| `MaxRequest` | 33,554,432 (32 MiB: the band at the pixel cap; the tight check) |
| `IdentifyBudget` | 134,217,728 (128 MiB) |
| `BufferBudget` | 335,544,320 (320 MiB) |
| `HeapCeiling` | 805,306,368 (768 MiB, above twice `BufferBudget`) |

The plan's task that adds the target records the four measured figures for one combined input, an interlaced
16,384 x 256 RGBA 16-bit PNG whose iCCP and XMP both inflate to 16,777,216 bytes (about 70 KiB of file), and its
non-interlaced twin, checks them against the table, and writes the final numbers into the target's source.

`InstrumentPrefixes`: `Darkraise.Imaging.Codecs`, `Darkraise.Imaging.Pixels`, `Darkraise.IO`. `SourcePaths`:
`src/Darkraise/Imaging/Codecs/Png`, the shared codec files `PngCodec` uses, named one by one (the plan lists them from
its references: `CodecBuffers.cs`, `DecodeLimits.cs`, `DecodeRequest.cs`, `IPixelSink.cs`, `IFormatChoosingSink.cs`,
`ImageHeader.cs`, `ImageInfo.cs`, `ImageMetadata.cs` and any others it uses), `src/Darkraise/Imaging/Pixels`,
`src/Darkraise/IO`, `src/Darkraise/Imaging/FileFormatException.cs` and `tests/Darkraise.Imaging.Testing/Fuzzing`.
`png-decode.dict` holds the PNG signature and the chunk names of the PNG specification's chunk table.

**Self-test targets.** `self-test-crash`, `self-test-hang`, `self-test-overcap`, `self-test-contract` and
`self-test-abort` share `png-decode`'s prefixes, have 1 MiB request figures and a 16 MiB `HeapCeiling`, no dictionary and no store, and on any non-empty
input respectively throw `InvalidOperationException`, spin without checking the token, request a 2 MiB buffer through
`CodecBuffers`, call `WriteRows` before `Begin`, and call `Environment.FailFast`. On an empty input they return, so
libFuzzer's first, empty unit passes.

### 3.3 Contract sink

`ContractSink` implements `IFormatChoosingSink`. Its `ChooseFormat` returns `native` except in mode 1, and it records
the choice; `PngCodec` asks any sink that implements the interface (`PngCodec.cs:232`), so this keeps modes 0 and 2
on the native path without a false `contract`. It records, without storing pixels: `ChooseFormat` at most once and
before `Begin`, its result among `available`; `Begin` once and before any `WriteRows`, with the format the sink chose
(or `native` when it was not asked); for each `WriteRows`: `plane` below the format's plane count, `y >= 0`,
`rowCount >= 1`, `y + rowCount` within that plane's height (`PixelFormat.PlaneSize(plane, Extent.Width,
Extent.Height)`), `y` equal to that plane's next expected row (top-down, no gap, no repeat), `stride >= rowBytes` and
`rows.Length >= (rowCount - 1) * stride + rowBytes`, where `rowBytes` is `Format.MinStride(plane, Extent.Width)` (it
takes the image width and derives the plane's own, `src/Darkraise/Imaging/Pixels/PixelFormat.cs:311`). It asserts no
completeness on a normal return: the decode contract does not promise every row before a typed failure.

### 3.4 Orchestrator (`tools/fuzz/run.py`)

Python 3, standard library only, like `tools/benchmarks/run.py`. `run.py --tools` prints the job's tool specs, as the
bench orchestrator does. A harness error exits 2 with its own message and is never a finding. Campaign steps:

1. Validate `--target` against `darkraise-fuzz list` and `--minutes` as an integer in 1-300. Refuse a ledger line
   (the run goes on, `ledger: null`) when `git status --porcelain` shows a change under the target's `SourcePaths`.
2. Build the driver: `clang -O2 -fsanitize=fuzzer [-resource-dir "$FUZZ_RESOURCE_DIR"] tools/fuzz/libfuzzer-dotnet.cc
   -o <work>/libfuzzer-dotnet`, with `-resource-dir` and its value present exactly when `FUZZ_RESOURCE_DIR` is set
   and non-empty in `run.py`'s environment (the job's link check, §3.7 step 2, exports it only when the host has no
   libFuzzer runtime installed). A failed build is a harness error.
3. Instrument: copy the published `darkraise-fuzz` directory, run `sharpfuzz <copy>/Darkraise.dll <prefixes...>`.
   Exit 2 when `sharpfuzz` exits non-zero or leaves `Darkraise.dll` byte-identical to the published one. The project
   publishes neither trimmed nor ReadyToRun: precompiled code would run instead of the instrumented IL.
4. Seeds: an empty `<work>/new` first, then the committed corpus, then `<work>/seeds` (each `--seeds` file in the three
   modes with repair on, §3.2). A self-test target gets `<work>/new` alone and no dictionary.
5. Campaign: `libfuzzer-dotnet --target_path=<copy>/darkraise-fuzz --target_arg=run=<target> -timeout=10
   -max_len=1048576 -max_total_time=<minutes*60> -print_final_stats=1 -artifact_prefix=<work>/findings/
   [-dict=<dict>] <seed dirs>`, with `DOTNET_GCHeapHardLimit=0x40000000` in the environment. Exactly one
   `--target_arg`, which works whether or not the pinned driver accepts repeats. libFuzzer writes new inputs into the
   first directory only and stops at its first crash or timeout; it may also write `slow-unit-` files and go on.
   `seconds` is the campaign process's monotonic wall time from its `INITED` line to its exit, cross-checked against
   libFuzzer's `Done N runs in S second(s)` line when present. `featuresInit` and `featuresFinal` are libFuzzer's
   `ft:` figure at `INITED` and at the end (the driver's coverage arrives as extra counters, so `cov:` is not the
   figure), and `corpusUnits` its final corpus count.
6. Classify each file in `findings/`, one replay process per file (`darkraise-fuzz replay <target> <file>`,
   uninstrumented, under the same heap limit, a 30-second process timeout): replay exit 1 gives the verdict's kind
   (`crash`, `hang`, `overcap`, `contract`) with its message and stack; a replay ended by a signal or any status other
   than 0, 1 and 2 is `crash`, its message the status and its stack the last 40 lines of its stderr; libFuzzer's
   artifact kind (`crash`, `timeout`, `oom`, `slow-unit`) goes beside it. A replay that passes is `unconfirmed` for a
   `crash-`, `timeout-` or `oom-` file, with the libFuzzer log's last exception or timeout line, and fails the job like
   any finding; for a `slow-unit-` file it goes in the report's `slowUnits` list and is not a finding.
7. Write the report, the proposed ledger line (§3.5) and the step summary, from the campaign and the classification.
8. Minimise: `libfuzzer-dotnet --target_path=<copy>/darkraise-fuzz --target_arg=run=<target> -timeout=10
   -merge=1 <work>/corpus <work>/new <committed corpus> <work>/seeds` into an empty `<work>/corpus`, bounded at 30
   minutes. A merge failure or timeout sets `mergeError` and `corpusOut: null` in the report, keeps the ledger line,
   and makes the exit 2.

Every libFuzzer and replay process starts in its own session (`start_new_session=True`); after it exits, or at its
own timeout, `run.py` sends SIGTERM and then SIGKILL to its process group, so no `darkraise-fuzz` child outlives it.
On SIGTERM or SIGINT, `run.py` stops the campaign the same way, writes a partial report marked `cancelled` with no
ledger line, and exits 2. Exit codes: 0 no finding; 1 at least one finding; 2 a harness error, a merge failure or a
cancellation.

`run.py take <artifact dir> [--repros]` brings a campaign back in one step: it appends the report's ledger line to the
target's `campaigns.jsonl`, refusing a run id and attempt already present (an absent attempt counts as 1), an invalid
attempt (amended 2026-11-30, register sweep 3), a cancelled report, a self-test target and a null ledger line; with `--repros` it copies each finding's input to `repros/` as `<kind>-<sha256 first 12>`; it replaces
`corpus/` with the artifact's `corpus/` when that is present and under 8 MiB, and says so when it is not.

### 3.5 Report and ledger

`fuzz-report.json` (amended 2026-11-30, register sweep 3): `schemaVersion` (1), `target`, `runId`, `runAttempt` (GitHub's run attempt, or null), `commit`, `codeHash`, `host` (hostname, CPU model,
logical CPUs), `startedAt` (UTC ISO 8601), `seconds`, `libFuzzerSeconds` (from the `Done` line, or null), `workers`
(1), `execs`, `featuresInit`, `featuresFinal`, `corpusUnits`, `corpusIn` and `corpusOut` (file counts; `corpusOut`
null on a merge failure), `findings` (each: `kind`, `artifactKind`, `file`, `sha256`, `message`, `exceptionType`,
`stackTrace`), `slowUnits`, `versions` (SharpFuzz, clang, .NET), `libFuzzerExit`, `mergeError`, `harnessError` (the error's
message, or null), `cancelled`, and `ledger` (the line below, or null for a self-test target, a harness error before
the campaign ended, a cancellation or uncommitted source changes). A campaign stopped by a harness error still writes
its report, with `harnessError` and the findings classified before the error.

`codeHash` is the SHA-256 of the target's `SourcePaths` object ids at the commit (`git rev-parse <commit>:<path>` for
each, joined in order), so it changes exactly when a source file of the codec, the shared code it uses, or the target
and oracle changes.

`tests/assets/verification/fuzz/<target>/campaigns.jsonl` gets one line per campaign, through `run.py take`:
`runId`, `runAttempt` (amended 2026-11-30, register sweep 3), `commit`, `codeHash`, `startedAt`, `seconds`, `workers`, `cpuSeconds` (`seconds * workers`), `execs`,
`featuresFinal`, `findings` (count, `unconfirmed` included), `host` (CPU model only; no hostname in a committed file).
R3's sum, for M13, is the `cpuSeconds` of lines with no findings whose `codeHash` equals the current one.

Which ended campaigns get the line (amended 2026-11-29, register sweep 2): a clean, non-self-test campaign with a
finding always gets it, and its `execs` and `featuresFinal` may be null when the log has no `INITED`, `Done` or `ft:`
line. A campaign with no finding needs the `Done` line, `execs > 0` and a non-null `featuresFinal > 0`. Growth over
`featuresInit` is not required, since a corpus can already reach every feature; a finding-free campaign whose
`featuresFinal` equals `featuresInit` prints `::warning::run.py: no new coverage (ft <n>)` to stderr and the step
summary, and still gets its line. Instrumentation that did not happen is caught before the campaign instead: §3.4
step 3 refuses a `Darkraise.dll` that `sharpfuzz` left byte-identical, and the fuzz project pins `PublishTrimmed` and
`PublishReadyToRun` to `false` (a tool test guards both).

Artifact `fuzz-<target>-<attempt>` (amended 2026-11-30, register sweep 3): `fuzz-report.json`, `corpus/` (minimised), `findings/`, `libfuzzer.log`; retention 90 days.

### 3.6 Store and replay theory

`tests/assets/verification/fuzz/<target>/` (under the asset root, reached through `VerificationAssets.Path`) holds
`corpus/`, the minimised corpus a session chose to commit, replaced by a campaign's merge rather than added to, and
only when the merge stays under 8 MiB in total; `repros/`, each finding's input named `<kind>-<sha256 first 12>`,
committed in the same commit as its fix; `<target>.dict`; and `campaigns.jsonl`. Both directories hold a `.gitkeep`.
`.gitattributes` gives `fuzz/*/corpus/**` and `fuzz/*/repros/**` `-text`, and `fuzz/*/campaigns.jsonl`
`merge=union`, so two branches appending do not conflict. `register.json` gains one asset per target,
`fuzz.<target>`: `kind` `corpus`, `requirementIds` `R3` and `R11`, `owningDoc` `fuzz/README.md`, `pathGlob`
`fuzz/<target>/**`, `storage` `git`, `gate` `commit`.

`FuzzReplayTests` (trait `Category=Fuzz`, every push) is a theory with one row `<target>/<corpus|repros>/<file>` per
committed file of every non-self-test target, dotfiles skipped; a target with no committed input contributes one row
skipped with "no committed inputs". Each row asserts the oracle's verdict, under its 60 s deadline, is `pass`. A
process-fatal repro, if it regresses, ends the test process rather than failing one row; the README says so.
`FuzzStoreTests` fails when a registered non-self-test target lacks its directory, `corpus/`, `repros/`, the
dictionary it names or its register asset, when one of its `SourcePaths` does not exist, or when its corpus passes
8 MiB.

### 3.7 CI job

`ci.yml` gains dispatch inputs `fuzz` (string, default empty) and `fuzz_minutes` (number, default 60). Exact strings,
which `tools/tests/test_workflows.py` pins:

- concurrency group: `ci-${{ github.ref }}-${{ github.event_name }}-${{ inputs.references }}-${{ inputs.corpus }}-${{ inputs.bench }}-${{ inputs.bench_rows }}-${{ inputs.fuzz }}-${{ inputs.aot }}-${{ inputs.fuzz != '' && github.run_id || '' }}`,
  so a second campaign never cancels a running one;
- `portable` job: `github.event_name != 'workflow_dispatch' || (inputs.references == '' && !inputs.bench && inputs.fuzz == '')`;
- `bench` job's refusal: `${{ inputs.windows || inputs.macos || inputs.corpus || inputs.references != '' || inputs.fuzz != '' || inputs.aot }}`;
- `fuzz` job: `github.event_name == 'workflow_dispatch' && inputs.fuzz != ''`.

Job `fuzz` runs on `[self-hosted, homelab, darkraise-linux]` with `timeout-minutes: 360`:

1. Refuse combined inputs (`windows`, `macos`, `corpus`, `references`, `bench`, `aot`); the `fuzz` and `fuzz_minutes`
   values reach the shell only through `env`; `fuzz` must match `^[a-z0-9-]+$` and `fuzz_minutes` must be an integer
   in 1-300.
2. Host check; `tools/ci-tool-check.sh $(python3 tools/fuzz/run.py --tools)`; then compile a one-line fuzz target
   with `clang -fsanitize=fuzzer`. When that does not link, fetch `libclang-rt-<N>-dev` without root (`apt-get
   download`, then `dpkg-deb -x` into a cache beside the LFS cache) and compose a resource directory from the host
   clang's resource directory plus the package's `lib` and `share`. Link through it with `-resource-dir`, then
   export it as `FUZZ_RESOURCE_DIR` through `$GITHUB_ENV` with a `::warning::` naming the package to install. Fail
   with the package's name when that link fails too.
3. Fetch the `conformance.png` LFS objects into the host cache, as the bench job does.
4. Set up .NET; `dotnet tool install SharpFuzz.CommandLine --version 2.3.0 --tool-path "$RUNNER_TEMP/tools"`.
5. `dotnet publish tests/Darkraise.Fuzzing -c Release -r linux-x64 --self-contained -o "$RUNNER_TEMP/fuzz"`.
6. `python3 tools/fuzz/run.py --target ... --minutes ... --published ... --sharpfuzz ... --seeds <PngSuite cases>
   --out "$RUNNER_TEMP/fuzz-out" --summary "$GITHUB_STEP_SUMMARY"`.
7. Upload artifact `fuzz-<target>-<attempt>` on `always()` (amended 2026-11-30, register sweep 3).
8. On `always()`: fail when a `darkraise-fuzz` process started by this job is still running, then kill it; shut down
   the build server.

A campaign holds one of the pool's two hosts for its length (up to 300 minutes), halving capacity for `feat/**`
pushes meanwhile; the README says so.

### 3.8 Third-party notices

`THIRD-PARTY-NOTICES.md` gains SharpFuzz (MIT, referenced as a NuGet package by `tests/Darkraise.Fuzzing` only, with
its dnlib dependency) and libfuzzer-dotnet (MIT, vendored). Core `Darkraise` and `Darkraise.Imaging.Testing` gain no
package reference.

## Acceptance

A1. [test, high] `FuzzCli list` prints every registered target as JSON with its id, instrumentation prefixes, source paths, the four budget figures, dictionary and self-test flag; M1 registers `png-decode` and the five self-test targets only.
A2. [test, high] Every file committed under `fuzz/png-decode/corpus/` replays through `png-decode` as `pass`.
A3. [test, neg, high] An input on which the codec throws a `FileFormatException` other than `CodecFaultException` is `pass`; one on which it throws anything else, `CodecFaultException`, `IOException`, `OutOfMemoryException` and an `OperationCanceledException` not raised by the deadline included, is `crash`, with the exception type and stack trace in the verdict.
A4. [test, neg, high] A run with a single `CodecBuffers` request over `MaxRequest`, requests before `MarkIdentifyDone` over `IdentifyBudget`, all requests over `BufferBudget`, or GC-measured bytes over `HeapCeiling` is `overcap`, naming the figure, also when the decode then returns or throws a typed `FileFormatException`; the same input gives the same request-based verdict on a cold and on a warm buffer pool; an interlaced 16,384 x 256 RGBA 16-bit PNG whose iCCP and XMP both inflate to 16,777,216 bytes, and its non-interlaced twin, are `pass`.
A5. [test, neg, high] A codec that writes rows before `Begin`, calls `Begin` twice or with a format other than the chosen one, chooses a format outside `available`, writes a row outside its plane's height or a plane past the format's count, leaves a gap or repeats a row within a plane, or passes a stride below the row size or a span shorter than its declared rows is `contract`; a planar 4:2:0 decode that writes each plane's true size is not, and a mode 0 decode through `ContractSink` is not.
A6. [test, neg, high] A run that does not finish by its deadline, or that ends with the deadline token's `OperationCanceledException`, is `hang` with a null stack trace and its last known state as the message; the test uses a short deadline and a fake target that spins on a flag the test releases afterwards.
A7. [test, high] In mode 1 a `png-decode` input whose native format has a BGRA option reaches the BGRA unpack path, and in mode 2 the region decode; an input whose IHDR, PLTE or IDAT bytes differ from a valid PNG's with stale CRCs reaches `Decode`'s row loop with repair on and is refused at the CRC check with repair off; `PngCrcRepair` returns a valid PNG byte-identical, leaves a truncated last frame and a 0xFFFFFFFF length untouched, returns an input shorter than 20 bytes unchanged, and never throws.
A8. [test, high] `FuzzCli replay` prints one JSON verdict line and exits 0 on `pass`, 1 on any other verdict, 2 on bad usage or an unknown target; it accepts `run=<target>` and `run <target>` as the campaign mode.
A9. [test, high] On every push, every committed corpus and repro file of every non-self-test target replays as `pass` in the portable suite, and a target with no committed input yields one skipped row; a repro committed without its fix fails that push.
A10. [test, neg, high] The workflow's fuzz strings are exactly §3.7's (checked in `test_workflows.py`): a fuzz dispatch combined with another dispatch input, a `fuzz_minutes` that is not an integer in 1-300, or a `fuzz` value outside `^[a-z0-9-]+$` fails before any build; the concurrency group carries `github.run_id` for a fuzz dispatch; a target `list` does not print fails before the driver is built.
A11. [test, high] `run.py` runs libFuzzer with exactly one `--target_arg` (`run=<target>`), `-timeout=10`, `-max_len=1048576`, `-max_total_time` equal to the minutes times 60, the target's dictionary, the empty output directory first and the committed corpus and the seeds (each PngSuite file with the selector bytes 3, 4 and 5 prepended) after it (a self-test target: the output directory alone, no dictionary), with `DOTNET_GCHeapHardLimit=0x40000000` in the environment, and instruments only the target's prefixes; it exits 2 before the campaign when `sharpfuzz` fails or leaves `Darkraise.dll` unchanged.
A12. [test, neg, high] Any finding fails the job (exit 1); each is classified by its own uninstrumented replay process as `crash`, `hang`, `overcap`, `contract` or `unconfirmed`, a replay ended by a signal or an unexpected status as `crash` with the status and its stderr tail, with libFuzzer's artifact kind beside it and its input in the artifact's `findings/`; a `slow-unit-` file whose replay passes goes in `slowUnits` and is not a finding.
A13. [test, high] After the campaign, with or without a finding, `run.py` writes `fuzz-report.json` with every §3.5 field (`seconds` from its own monotonic clock, `featuresInit` and `featuresFinal` from libFuzzer's `ft:`) and then minimises into the artifact's `corpus/`; a merge failure keeps the ledger line, sets `mergeError` and `corpusOut: null`, and exits 2; the ledger line carries `codeHash` and no hostname, and is null when the target's `SourcePaths` have uncommitted changes.
A14. [test, neg, high] A harness error (driver build, instrumentation, a libFuzzer exit with neither a finding nor the time limit reached) or a SIGTERM exits 2 with its own message, writes no ledger line, and its report lists only the findings classified before the error (amended 2026-11-30, register sweep 3), and leaves no process of its own process groups running.
A15. [test, high] `run.py take` appends a report's ledger line to `campaigns.jsonl`, refuses a run id and attempt already taken (amended 2026-11-30, register sweep 3), a cancelled report, a self-test target and a null ledger line, copies findings to `repros/` as `<kind>-<sha256 first 12>` only with `--repros`, and replaces `corpus/` only when the artifact's corpus is under 8 MiB.
A16. [demo, high] On the pool, each self-test target's dispatch ends with exactly one finding of its kind (`crash`, `hang`, `overcap`, `contract`, and `crash` with an abort status for `self-test-abort`), and the job's final process check finds no `darkraise-fuzz` process left on the host.
A17. [demo, confirmed] One `fuzz=png-decode fuzz_minutes=60` dispatch of the branch starts without a finding on any seed, fuzzes for at least 55 minutes on the pool with `featuresFinal` above `featuresInit`; its report and summary are read back, and `run.py take` commits its ledger line and, when under 8 MiB and new, its minimised corpus. A real decoder bug it finds is fixed in this branch with its repro committed beside the fix, and a further dispatch then shows the 55 clean minutes.
A18. [test, neg, high] Core `Darkraise` and `Darkraise.Imaging.Testing` gain no package reference; SharpFuzz 2.3.0 is referenced only by `tests/Darkraise.Fuzzing`; `THIRD-PARTY-NOTICES.md` names SharpFuzz and libfuzzer-dotnet, and the vendored driver carries a §5.2 origin header naming its upstream commit.
A19. [test, high] `register.json` holds a `fuzz.png-decode` asset with every §3.6 field, and `FuzzStoreTests` fails when a registered non-self-test target lacks its directory, `corpus/`, `repros/`, dictionary or asset, names a `SourcePaths` entry that does not exist, or has a corpus over 8 MiB.
A20. [demo, high] `tests/assets/verification/fuzz/README.md` documents the layout, the verdict kinds, how to add a target (checksum repair included), how to run a campaign and what it costs the pool, `run.py take`, how to triage an `unconfirmed` finding, what a process-fatal repro does to the test run, and the ledger fields with R3's summing rule.

## Riskiest assumption

SharpFuzz 2.3.0 and libfuzzer-dotnet work together on .NET 10 on the pool's Linux hosts. Evidence so far
(2026-11-27): SharpFuzz and SharpFuzz.CommandLine 2.3.0, released 2026-06-16, list net10.0 as compatible
(https://www.nuget.org/packages/SharpFuzz.CommandLine); the CLI takes prefixes after the assembly path
(https://github.com/Metalnem/sharpfuzz/blob/master/docs/fuzzing-dotnet-core.md); the driver is one C file built with
`clang -fsanitize=fuzzer`, caps an input at 1 MiB and traps on a non-zero child status
(https://github.com/Metalnem/libfuzzer-dotnet/blob/master/libfuzzer-dotnet.cc). The rest is undocumented:
**unverified — the plan's first task verifies it**, as a spike that needs none of the harness: the vendored driver, a
three-behaviour SharpFuzz program (return, throw, spin) and a bare dispatch job. It records here, for each check, the
result and the fallback taken when the check fails, so a failure does not reopen the design:

| Check | Fallback when it fails | Result (spike, 2026-11-27) |
| --- | --- | --- |
| `-fsanitize=fuzzer` links on both pool hosts | the tool check names the runtime package; installed once per host | failed on `primary` (clang 21) and `secondary-25-10-2028` (clang 19): `libclang_rt.fuzzer.a` missing, and jobs cannot sudo (runs 46033494209, 46033568007, 46034746652, 46034794740); fallback taken: the rootless runtime copy (next row) |
| the libFuzzer runtime links from a rootless copy (added by the auto run's Fable ruling, 2026-11-27) | the owner installs `libclang-rt-<N>-dev` once per host | works on both hosts: the Link check fetches `libclang-rt-21-dev` 1:21.1.8-6ubuntu1 and `libclang-rt-19-dev` 1:19.1.7-3+b1 with `apt-get download`, extracts them into a cache beside the LFS cache, and the driver links with `-resource-dir "$FUZZ_RESOURCE_DIR"` (runs 46038055141, 46038120971, 46039750173, 46039795722); a `::warning::` names the package to install |
| libFuzzer's `ft:` grows from the instrumented prefixes | none: the engine decision returns to the owner | grows from a seeded PNG: `return` 297 → 513 and 297 → 588 (runs 46038055141, 46038120971), 297 → 533 and 297 → 506 (46039795722, 46039750173); `Darkraise.dll` changes when instrumented |
| edges hit on the oracle's worker thread count (plan Task 1) | the oracle's threading returns to the pending list | count: `return-thread` 297 → 518 on `primary` and 297 → 522 on `secondary` (runs 46039795722, 46039750173), once the worker starts after `Fuzzer.LibFuzzer.Run`; started before it, the instrumented `PngCodec` constructor throws on the unset trace map (runs 46038055141, 46038120971), so no instrumented code may run before `Run` |
| `-timeout` fires through the driver | `run`'s oracle deadline drops to 10 s and is the hang detector | fires: `-timeout=5` ends a spinning input with `ERROR: libFuzzer: timeout`, exit 70 and a `timeout-` artifact on both hosts |
| `-merge=1` works through the driver | the artifact carries the unminimised union; the 8 MiB rule decides what is committed | works: exit 0, 33 → 30, 51 → 43, 41 → 32 and 39 → 33 units on both hosts |
| how many `--target_arg` the driver takes | none needed: one argument is passed either way | one: `parse_flags` keeps the first; given two, the child receives only `spike=args` |
| what the driver does when the child dies abruptly | the replay's exit status classifies it (§3.4 step 6) | the driver calls `exit(1)` inside the callback (its `The child process terminated unexpectedly.` is buffered and never reaches the log), so libFuzzer reports `fuzz target exited`, exits 77 and writes a `crash-` artifact on both hosts (runs 46039750173, 46039795722); a thrown exception is `deadly signal`, exit 77, `crash-` artifact; the fallback applies |
| whether the child survives the driver | covered by the process-group kill and the job's final check | sometimes: a child was still alive just after the driver exited in one run on each host (merge on `secondary`, run 46039750173; args on `primary`, run 46039795722), and the group kill removed it; the fallback applies |

## Critic findings

Architecture critic, 2026-11-27: 0 Blocker, 2 High, 9 Medium, 4 Nit; every one fixed. Fable round 1 accepted every
answer except the budget derivation of the first High, re-answered below.

- [High, fixed] Over-cap depended on the buffer pool's state and a budget sized for memory the codec never holds:
  counted through `CodecBuffers.AcquiredForTests`; after Fable round 1, the budgets are sums of requests derived from
  `PngChunkReader` and `PngCodec`, with `MaxRequest` as the tight check (§3.1, §3.2, A4).
- [High, fixed] No time bound or `hang` verdict in the oracle: deadline worker and `hang` kind (§3.1, A6).
- [Medium, fixed] A second fuzz dispatch cancelled the first and lost its hours: `github.run_id` in the group, a
  cancelled report on SIGTERM, the pool cost stated (§3.4, §3.7, A10, A14).
- [Medium, fixed] `seconds` came from final stats that hold no elapsed time: measured by `run.py`'s clock (§3.4, A13).
- [Medium, fixed] The ledger could not tell which code was fuzzed: `codeHash` and M13's summing rule; `run.py take`
  (§3.4, §3.5, A15).
- [Medium, fixed] Contract sink arithmetic wrong for planar and subsampled formats: per-plane sizes, `stride >=
  rowBytes` (§3.3, A5).
- [Medium, fixed] BGRA and region decode paths unreachable: a selector byte (§3.2, A7).
- [Medium, fixed] `timeout-` and non-reproducing findings unchecked: every finding replayed; `unconfirmed` (§3.4, A12).
- [Medium, fixed] The .NET child could outlive libFuzzer: process sessions, group kills, a final job check (§3.4,
  §3.7, A14, A16).
- [Medium, fixed] A 10 s wall-clock assertion per push: replaced by the oracle's 60 s deadline (§3.1, §3.6).
- [Medium, fixed] Store outside the asset root, empty `repros/`, unbounded corpus: under
  `tests/assets/verification/fuzz/`, `.gitkeep`, replace-not-append, 8 MiB (§3.6, A19).
- [Nit, fixed] `Identify` allocation contract: `IdentifyBudget` (§3.1, §3.2).
- [Nit, fixed] The `fuzz` input's path to the shell: `env` only, regex-checked (§3.7, A10).
- [Nit, fixed] The `CodecFaultException` rule's reason and libFuzzer's stop-at-first-finding: stated (Decisions,
  §3.4).
- [Nit, fixed] Self-test targets pointed at a missing corpus: output directory alone (§3.4, A11).

## Review rulings

Fable round 1 (2026-11-27), applied in this revision:

- Over-cap budgets re-derived as sums of requests; `MaxRequest` added; `HeapCeiling` above twice `BufferBudget`;
  synthetic peak inputs named (§3.1, §3.2, A4).
- CRC repair in `png-decode` via a second selector dimension; checksum repair a rule for later targets (§3.2, A7).
- Exactly one `--target_arg`, `run=<target>`; the vendored driver stays unpatched (§3.4, A11).
- The first task is a standalone spike, with a fallback per check (Riskiest assumption).
- Child death classified from the replay's exit status; `self-test-abort`; one replay process per file (§3.4, A12, A16).
- The report and ledger line are written before the merge; a merge failure keeps the ledger line (§3.4, A13).
- `slow-unit-` artifacts replayed; a passing one is listed, not a finding (§3.4, A12).
- Coverage recorded (`featuresInit`, `featuresFinal`, `corpusUnits`); an unchanged instrumented DLL is a harness error
  (§3.4, §3.5, A11, A13).
- `MinStride` takes the image width (§3.3).
- `codeHash` covers the target and oracle source (§3.2, §3.5).
- `run.py take` (§3.4, A15).
- Acceptance retagged and split: A16 demo with a final process check, A2's campaign clause moved to A17, A6 without a
  wall-clock bound, `FuzzCli` testable in the portable suite (A1, A8), A10 checked as pinned strings.
- The tool check links a one-line fuzz target; the tool list comes from `run.py --tools` (§3.7).
- Exact workflow strings; `fuzz_minutes` an integer (§3.7, A10).
- The target enforces the 1 MiB input ceiling itself (§3.2).
- `ContractSink` returns `native` outside mode 1 and checks the chosen format reaches `Begin`; region at least 1 x 1
  (§3.2, §3.3, A5).
- A `hang` has a null stack and a defined last known state; the verdict carries any thrown exception (§3.1, A6).
- One reused worker thread under `run` (§3.1).
- The merge includes the three-mode seeds (§3.4).
- Store details: asset fields, scoped `-text`, `merge=union` for the ledger, a skipped row for a target with no
  inputs, the project in the solution (§2, §3.6).
- Replays under the same heap limit; no ledger line with uncommitted source changes; a target decodes on the oracle's
  thread; the driver header per §5.2 (§3.1, §3.4, Decisions).

Fable round 2 (2026-11-27): both Highs closed; applied: one combined peak input in §3.2 and A4; `MaxRequest` strict
and without margin; the chunk-payload term and the 16.1 MiB even-row figure; a 16 MiB `HeapCeiling` for self-test
targets; `PngCrcRepair`'s stop conditions and no-throw rule (A7); the seed selector bytes 3, 4, 5 (§3.2, A11).

- Fable's two undecided items were settled at the spec review: Decisions 6 and 7.
