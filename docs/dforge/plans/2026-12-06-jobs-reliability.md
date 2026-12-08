# Jobs reliability Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Fix the six audited defects of `src/Darkraise/Jobs` (a lost queue, a running job re-enqueued, a stale completion, a recurring job fired twice, deep continuations left waiting, an unbounded shutdown) in the core module and the file store, each with a regression test seen failing first.

**Architecture:** One internal helper (`DurableJsonFile`) gives the three kinds of store file a backup, a kept corrupt copy and a restore. `JobRecord` gains two internal, JSON-only properties (`ClaimId`, `HeartbeatAt`); the file store refuses an update under a stale claim, renews a heartbeat and decides the abandoned-job sweep under its own lock, through default methods on `IJobStorage` that leave the EF Core store unchanged. The executor renews its claim on a `TimeProvider`, checks every transition it writes and fails whole continuation chains; the recurring advance becomes conditional; `StopAsync` is bounded by `JobsOptions.ShutdownTimeout`.

**Tech Stack:** .NET 10 (BCL only in `Darkraise`), source-generated `System.Text.Json`, `TimeProvider`, `Darkraise.Testing` (`tests/Darkraise.Core.Tests`, JIT and NativeAOT), xUnit v3 (`tests/Darkraise.Tests`, the reflection guard only), GitHub Actions (`ubuntu-24.04`, `windows-latest`, `macos-latest`).

**Spec:** docs/dforge/specs/2026-12-06-jobs-reliability-design.md

**Execution:** inline — `claude --model opus --effort high` — seven tasks score 8 with risk 3 (data loss in the store files, concurrency between workers, servers and the sweep)

**Parallelism:** sequential — inline execution

**Task check:** none — full suite every 3 tasks

**Integration check:** `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 3000 tools/test.sh --project core --exclude-trait Category=Corpus`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: GitHub-hosted ubuntu-24.04, Windows Git Bash, macOS — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none — the plan works in place in `/root/repositories/darkraise-framework-improvement`

**Plan review:** 2026-12-06 — dforge:judge-opus — executability 12 / coherence 15 / coverage 18 / assumptions 13 (round 1)

## Global Constraints

- Nothing changes under `src/Darkraise.Jobs.EFCore`, `src/Darkraise/Data`, `src/Darkraise.DataProvider.EFCore*`, `src/Darkraise/Imaging`, `src/Darkraise.Win32UI/Imaging` or `src/Darkraise.Imaging.Editor` (spec §2). Their tests are not edited either; a failure there is reported, not fixed.
- `JobRecord` gets no new public member: its public properties stay the twenty of today (spec §2, §3.8). `ClaimId` and `HeartbeatAt` are `internal`.
- `Darkraise` stays BCL-only with no native import, `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended`: a change adds no warning (`tools/warnings.sh core`), every new public type and member has XML documentation (CS1591 is an error in CI), and JSON goes only through the source-generated `JobStorageJsonContext` (NativeAOT).
- No new option for the heartbeat interval and no public clock option (spec §2). A `TimeProvider` enters only through internal constructors; every public constructor passes `TimeProvider.System` (spec §3.7).
- Tests live in `tests/Darkraise.Core.Tests/Jobs` on `Darkraise.Testing` (namespace `Darkraise.Tests.Jobs[.Server|.Storage|.Client]`, the usings the neighbouring files have, never `using Xunit;`); only the reflection guard of Task 1 lives in `tests/Darkraise.Tests` on xUnit, in its `Portability` folder (never `using Darkraise.Testing;` there, and never a file under `tests/Darkraise.Tests/Jobs`, a folder `MigrationBaselineTests` keeps empty).
- Time in tests is driven by `tests/Darkraise.Core.Tests/ManualClock.cs`, the suite's one manual clock (`ManualClockGuardTests` fails on a second one). No test added here waits on the wall clock for a result, none carries `Category=Timing`, and none runs the server's polling loops against time: a test waits on a signal (a `TaskCompletionSource` a job body or a wrapping store completes), never on a sleep (spec §4).
- A test advances the clock only when the timer it means to fire is armed, and reads the store only after the write it checks has returned. `ManualClock.Advance` with no due timer only moves the time, so an advance that comes before the code armed its `Task.Delay` fires nothing and the next wait hangs. The rule: wait for the expected `clock.Armed` count first (`AdvanceWhenArmedAsync` when the timer is the clock's only one; otherwise a private helper that polls `clock.Armed` with `Task.Delay(1)` and throws `TimeoutException` after 3 seconds, as `AdvanceWhenArmedAsync` does), then advance, then await the signal of the store call the timer started (Contracts C14).
- Two servers over one store are two `FileJobStorage` instances over one directory in one process (spec §4).
- Every test class that wraps an `IJobStorage` forwards `RenewClaimAsync`, `RequeueAbandonedJobsAsync` and, from Task 10 on, `TryAdvanceRecurringJobAsync` to its inner store. `DefaultsOnlyStorage` (Contracts C7) is the one wrapper that forwards none of them, on purpose. The two wrappers that exist today (`CancelAfterFetchStorage`, `ProbeStorage`) get their first two forwards in Task 9; until then they run on the interface defaults, which behave as the code before this plan did.
- Each regression test of D1 to D6 is run and seen to fail on the code before its fix (every task's Step 2); a test that cannot fail before the fix is reported, not kept silently.
- No test creates a window; Jobs tests need none.
- Builds and test runs on this host run under the memory cap with an explicit timeout: a filtered run is `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~<text>"` (it builds, runs the xUnit host and `darkraise-core-tests`, and shuts the build server down). After any other `dotnet` build or publish run `dotnet build-server shutdown`. `/tmp` is a small shared tmpfs: point `TMPDIR` at a directory under `/var/tmp` for a NativeAOT publish and for the flush measurement. After a killed `ilc`, delete `obj/**/native/<name>.o` before the next publish. Kill only processes you started.
- Format every changed C# file with `csharpier format <files>` (standalone CLI, printWidth 130), never `dotnet csharpier`.
- Comments: none by default; one only where the reason is not obvious from the code. Existing comments stay unless their code goes.
- Commits: `<type>(<scope>): <subject>`, subject at most 50 characters, imperative, no period, no attribution line. `docs/dforge` is git-ignored: its files are staged with `git add -f`.
- Pushes: none before Task 12. Task 12 pushes the branch the run works on, which must match `feat/**`, with `ALLOW_PUSH=1 git push -u origin HEAD`, and dispatches `ci.yml` once with `windows=true macos=true` (spec §5 and Decision 5; the owner approved that push and dispatch at the spec review on 2026-12-06, so it is the owner's instruction and not a ruling). A fix for a red run is pushed the same way. Never `master`, never a tag, no merge (`Finish: keep`).
- Windows: a file cannot be moved over, or away from under, a handle another stream still holds open. Every stream the store opens is disposed before a `File.Move`, and tests dispose theirs before the store runs.
- Windows Git Bash: a native program (`git.exe`, `jq.exe`) given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve the directory with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

Spec sections are cited as §n, acceptance statements as A<n>. `<file>` is a store file's full path.

- **C1 Claim fields** (`src/Darkraise/Jobs/JobRecord.cs`). `[JsonInclude] internal string? ClaimId { get; set; }` and `[JsonInclude] internal DateTime? HeartbeatAt { get; set; }` (UTC). JSON names `claimId` and `heartbeatAt`; absent properties read as null.
- **C2 Durable file helper** (`src/Darkraise/Jobs/Storage/DurableJsonFile.cs`, `internal static class DurableJsonFile`, namespace `Darkraise.Jobs.Storage`).
  - `internal readonly record struct DurableFileOptions(bool Flush, bool RestartEmptyWhenUnrecoverable, ISimpleLogger? Logger)`.
  - `static Task<T?> ReadAsync<T>(string path, JsonTypeInfo<T> typeInfo, Func<T, bool> isValid, DurableFileOptions options, CancellationToken cancellationToken) where T : class`: the read of §3.1. Returns null when the file and its backup are both missing, and in restart-empty mode when nothing is readable; throws C3 otherwise when nothing is readable.
  - `static Task WriteAsync<T>(string path, T value, JsonTypeInfo<T> typeInfo, DurableFileOptions options, CancellationToken cancellationToken)`: the write of §3.1.
  - Names: `<file>.tmp`, `<file>.bak`, `<file>.corrupted-<h>` where `<h>` is the first 16 lowercase hexadecimal digits of the SHA-256 of the unreadable bytes.
  - Bytes written: the UTF-8 byte order mark followed by the UTF-8 JSON, which is what `File.WriteAllTextAsync(path, json, Encoding.UTF8)` writes today.
  - Warnings, each written once through `options.Logger?.Warning`: after a restore of an unreadable file, `Job storage file '<file>' was unreadable and was restored from '<file>.bak'; the unreadable copy is kept as '<copy>'. The last change to the file is lost.`; after a restore of a missing file, `Job storage file '<file>' was missing and was restored from '<file>.bak': a write was interrupted or the file was removed. Nothing acknowledged is lost.`; in restart-empty mode, `Job history file '<file>' was unreadable and has no readable backup; it restarts empty. The unreadable copies are kept beside it.`
- **C3 Corruption exception** (`src/Darkraise/Jobs/Storage/JobStorageCorruptedException.cs`). `public sealed class JobStorageCorruptedException : Exception` with `public JobStorageCorruptedException(string filePath, string preservedCopyPath, Exception? innerException = null)`, `public string FilePath { get; }` and `public string PreservedCopyPath { get; }`. `FilePath` is the main file when it is unreadable (read case 4) and the backup when the main file is missing (case 5); `PreservedCopyPath` is the kept copy of that same file. Message: `Job storage file '<FilePath>' is unreadable and has no readable backup. Repair or delete both '<file>' and '<file>.bak'; the unreadable content is kept as '<PreservedCopyPath>'.`
- **C4 `FileJobStorage` constructors.** Public `FileJobStorage(FileStorageOptions? options = null)` (unchanged) and `FileJobStorage(FileStorageOptions? options, ISimpleLogger? logger)`; internal `FileJobStorage(FileStorageOptions? options, ISimpleLogger? logger, TimeProvider timeProvider)`. The registrations pass the logger named `Jobs.Storage`.
- **C5 Store methods** (`IJobStorage`, default interface methods; `FileJobStorage` overrides all three).
  - `Task<bool> RenewClaimAsync(JobRecord job, DateTime now, CancellationToken cancellationToken = default) => Task.FromResult(true);` The file store sets `HeartbeatAt = now` on the persisted record and on `job` and writes nothing else; false when the persisted record is missing, not `Processing`, or carries another `ClaimId`.
  - `Task<IReadOnlyList<JobRecord>> RequeueAbandonedJobsAsync(DateTime abandonedBefore, CancellationToken cancellationToken = default)`: re-enqueues every `Processing` job whose `HeartbeatAt ?? StartedAt` is not null and is at or before `abandonedBefore`, setting `State = Enqueued` and clearing `StartedAt`, `ServerName`, `CancellationRequestedAt`, `ClaimId` and `HeartbeatAt`; returns the re-enqueued records. Default body: read `GetJobsByStateAsync(JobState.Processing, 0, int.MaxValue)`, apply the same test and the same changes, keep a job only when `UpdateJobAsync(job, JobState.Processing)` returns true. The file store decides and writes under one lock.
  - `async Task<bool> TryAdvanceRecurringJobAsync(RecurringJobRecord recurringJob, DateTime? expectedNextExecutionAt, CancellationToken cancellationToken = default)`: default body upserts and returns true. The file store returns false, writing nothing, when the recurring job is gone or its persisted `NextExecutionAt` differs from `expectedNextExecutionAt`.
- **C6 Claim rule of `FileJobStorage`** (§3.2). `FetchNextJobAsync` sets `ClaimId` to a new `Guid.NewGuid().ToString("N")` and `HeartbeatAt` and `StartedAt` to the time provider's `GetUtcNow().UtcDateTime`. `UpdateJobAsync` applies only when the persisted state equals `expectedState` and the persisted `ClaimId` equals the caller's (ordinal, null equals null); a write whose state is not `Processing` stores `ClaimId = null` and `HeartbeatAt = null`; a write that stays `Processing` stores the later of the two `HeartbeatAt` values.
- **C7 `DefaultsOnlyStorage`** (`tests/Darkraise.Core.Tests/Jobs/DefaultsOnlyStorage.cs`, `internal sealed class DefaultsOnlyStorage(IJobStorage inner) : IJobStorage`, namespace `Darkraise.Tests.Jobs`): forwards the interface's abstract members to `inner` and implements none of C5's three methods.
- **C8 Continuation chain** (`src/Darkraise/Jobs/JobContinuations.cs`, `internal static class JobContinuations`, namespace `Darkraise.Jobs`). `static Task FailChainAsync(IJobStorage storage, string parentJobId, string? serverName, ISimpleLogger? logger, DateTime now, CancellationToken cancellationToken = default)`. For each failed continuation: `State = Failed`, `CompletedAt = now`, `LastError` and the history entry's `Reason` both `Parent job '<direct parent id>' permanently failed`, history `State = Failed`, `Timestamp = now`, `ServerName = serverName`.
- **C9 Cancellation signal.** `IJobCancellationSignal` gains `void Unregister(string jobId, CancellationTokenSource cancellationTokenSource) => Unregister(jobId);`. `JobCancellationSignal` overrides it and removes the entry only while it still holds that source.
- **C10 Executor** (`src/Darkraise/Jobs/Server/JobExecutor.cs`).
  - Constructor: the six parameters of today, then `TimeProvider? timeProvider = null` (null means `TimeProvider.System`).
  - `Task ExecuteAsync(JobRecord job, CancellationToken cancellationToken, CancellationToken abandonToken = default)`: `cancellationToken` is the server's shutdown token; when `abandonToken` fires the renewal stops and nothing else changes.
  - Renewal token: the renewal loop has one token, cancelled by `abandonToken` and by the executor's own stop request when the body has ended, never by the shutdown token. The loop passes that token to `Task.Delay` and to `RenewClaimAsync`, so a store call in flight sees the stop.
  - Refused transition warning: `Job <id>: the store refused the transition to <State>; another party owns the job.` Lost-claim warning: `Job <id> lost its claim; this execution is cancelled and writes no outcome.` Either gets the suffix ` The stored record is Processing with no claim: a server older than the claim change is probably writing this directory.` when `GetJobAsync` then shows the job `Processing` with a null `ClaimId`.
- **C11 Scheduler pass.** `internal Task RunOnceAsync(DateTime now, CancellationToken cancellationToken)` on `RecurringJobScheduler`: one pass over the recurring jobs for `now`; the loop calls it.
- **C12 Shutdown.** `public TimeSpan ShutdownTimeout { get; set; }` on `JobsOptions`, default 30 seconds. `JobServer` gets an internal constructor that adds `TimeProvider timeProvider` after `JobRegistry registry`. `JobWorker.Start(CancellationToken cancellationToken, CancellationToken abandonToken)` and `internal string? CurrentJobId { get; }` on `JobWorker`. `MaintenanceTask` gets an internal constructor that adds `TimeProvider timeProvider`. Warning for each job still running when the time is up: `Job <id> was still running when the shutdown timeout of <seconds>s passed; it stays Processing until the abandoned-job sweep re-enqueues it.`
- **C13 Register.** `docs/dforge/registers/2026-12-06-jobs-reliability.md`; the register script is `bash /root/.claude-alt/plugins/cache/darkraise/dforge/5.5.2/scripts/register`.
- **C14 `RenewalProbeStorage`** (`tests/Darkraise.Core.Tests/Jobs/Server/RenewalProbeStorage.cs`, `internal sealed class RenewalProbeStorage(IJobStorage inner) : IJobStorage`, namespace `Darkraise.Tests.Jobs.Server`): forwards every member to `inner`, C5's methods included, and gives a test its signals.
  - `Task RenewalCompleted(int count)`: completes when the `count`-th call of `RenewClaimAsync` has returned or thrown (calls are counted from 1 over the wrapper's life, so a signal cannot be missed by asking late).
  - `Func<JobRecord, DateTime, CancellationToken, Task<bool>>? OnRenew { get; set; }`: when set, a renewal calls it in place of `inner.RenewClaimAsync`, so a test can throw, return false, or hold the call until the token it receives is cancelled.
  - `Task<bool> UpdateReturned(string jobId, JobState state)`: completes, with the update's result, when `UpdateJobAsync` has returned for a record with that id whose `State` is `state`; asked after the call returned, it is already complete.

## Assumptions (evidence)

- EF Core 10.0.3 maps no internal property, so `ClaimId` and `HeartbeatAt` add no column to the job tables: probed 2026-12-06 with a stand-in class (spec §Riskiest assumption); against the real `JobsDbContext` it is unverified — Task 1 verifies it before anything is built on the two properties.
- Reflection-based `System.Text.Json` emits `[JsonInclude]` internal properties, and a source-generated context in a second assembly that lists `JobRecord` may report SYSLIB1038 (spec §3.8, an inference from the .NET documentation): unverified — Task 1 verifies both and Task 12 writes the `CHANGELOG.md` line they call for.
- `File.WriteAllTextAsync(path, text, Encoding.UTF8)` writes a byte order mark, so today's store files start with `EF BB BF` (`src/Darkraise/Jobs/Storage/FileJobStorage.cs`, `WriteJobsAsync`; https://learn.microsoft.com/dotnet/api/system.text.encoding.utf8). Task 2's test `Write_output_starts_with_the_byte_order_mark` pins it.
- `Task.Delay(TimeSpan, TimeProvider, CancellationToken)` arms its timer through `TimeProvider.CreateTimer`, which `ManualClock` overrides (`tests/Darkraise.Core.Tests/ManualClock.cs`, `CreateTimer`; https://learn.microsoft.com/dotnet/api/system.threading.tasks.task.delay), so the renewal loop and the stop timeout move only when a test advances the clock.
- No Jobs test pins the old `<file>.corrupted` name or the "corrupt file reads as empty" behaviour: `rg -n corrupted tests/Darkraise.Core.Tests/Jobs` printed nothing on 2026-12-06.
- `darkraise-core-tests` has access to the `Darkraise` assembly's internals (`src/Darkraise/Darkraise.csproj`, `InternalsVisibleTo Include="darkraise-core-tests"`), as `MaintenanceTaskTests` and `JobShutdownWriteTests` already use `MaintenanceTask` and `JobExecutor`.
- `<state>/suites.tsv` does not exist in this checkout (2026-12-06), so no recorded full-suite duration: the Task check line is rule 4.
- The two-rename write and the restore behave on Windows and macOS as on Linux: unverified on this Linux host — Task 12 verifies it through the `windows=true macos=true` dispatch (spec §5).
- `Path.GetTempPath()` honours `TMPDIR` on Linux (https://learn.microsoft.com/dotnet/api/system.io.path.gettemppath), which the flush measurement of Task 3 relies on, since the Jobs tests write under the temporary folder.
- `tests/Darkraise.Tests/Jobs` must hold no xUnit file, and `tests/Darkraise.Tests/Portability` holds exactly the files its guard lists (`tests/Darkraise.Tests/Testing/Platform/MigrationBaselineTests.cs`, `MovedFolders` and `PortabilityFiles`, read 2026-12-06), so Task 1 puts the reflection guard in `Portability` and adds its path to `PortabilityFiles`.
- Once the renewal token is cancelled, the renewal's `Task.Delay` timer is gone when `Cancel()` returns: `ManualClock`'s timer removes itself on `Dispose` (`tests/Darkraise.Core.Tests/ManualClock.cs`, `ManualTimer.Dispose`); that a cancelled `Task.Delay` disposes its timer inside `Cancel()` is an inference from the runtime's behaviour, unverified — Task 9 verifies it (`Renewal_outlives_the_shutdown_token_and_stops_at_the_abandon_token` asserts `clock.Armed`).
- Plan review round 1, executability 12 (borderline): decided to go on without a second round. Its cause was the six test-harness findings on Tasks 1, 9 and 11, all fixed in this plan: the guard's folder, the arm-then-advance rule in Global Constraints, C14's signals, and the renewal token of C10 as the sync point of the stop.
- Plan review round 1, assumptions 13 (borderline): decided to go on without a second round. The two assumptions the review found unstated are now above with their evidence (the migration guard's folders, the timer's removal on cancel), and the flush is measured on one test set (Task 3 Step 5).

## Task index

1. Claim fields on JobRecord and the EF Core probe
2. Durable JSON file helper
3. File store reads and writes through the helper
4. Claims in the file store
5. Sweep decides in the store
6. Executor checks every transition
7. Continuation chains fail as a whole
8. Cancellation signal keeps a re-run's registration
9. Executor renews its claim
10. Recurring occurrences fire once
11. Bounded shutdown
12. Documentation, flush cost and CI

---

### Task 1: Claim fields on JobRecord and the EF Core probe

**Files:**
- Modify: `src/Darkraise/Jobs/JobRecord.cs`
- Test: `tests/Darkraise.Core.Tests/Jobs/JobRecordClaimTests.cs` (create)
- Test: `tests/Darkraise.Tests/Portability/JobRecordSurfaceTests.cs` (create; xUnit, namespace `Darkraise.Tests.Portability`)
- Modify: `tests/Darkraise.Tests/Testing/Platform/MigrationBaselineTests.cs` (`PortabilityFiles` gains `"Portability/JobRecordSurfaceTests.cs"`, in the list's ordinal order)

**Interfaces:**
- Consumes: nothing.
- Produces: C1.

**Items:** 7

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Core.Tests/Jobs/JobRecordClaimTests.cs::Claim_fields_round_trip_through_the_storage_context` (unit): given a `JobRecord` with `ClaimId = "c1"` and `HeartbeatAt = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc).AddTicks(7)`, serialised with `JobStorageJsonContext.Default.JobRecord`, asserts the JSON contains `"claimId": "c1"` and a `"heartbeatAt"` property, and that deserialising it gives `ClaimId == "c1"` and the same `HeartbeatAt` to the tick; fails today because `JobRecord` has neither property (the test does not compile).
- `tests/Darkraise.Core.Tests/Jobs/JobRecordClaimTests.cs::A_record_written_before_the_claim_reads_null` (unit): given the JSON of a record serialised with only `id`, `jobTypeName` and `state`, asserts `ClaimId` and `HeartbeatAt` are null after deserialising; fails today for the same reason.
- `tests/Darkraise.Tests/Portability/JobRecordSurfaceTests.cs::Public_properties_are_exactly_the_twenty` (unit, A35): asserts the ordinally sorted names of `typeof(JobRecord).GetProperties(BindingFlags.Public | BindingFlags.Instance)` equal `ArgsTypeName, CancellationRequestedAt, CompletedAt, CreatedAt, Id, JobTypeName, LastError, LastErrorStackTrace, MaxRetries, NextRetryAt, ParentJobId, RecurringJobId, RetryBaseDelaySeconds, RetryCount, ScheduledAt, SerializedArgs, ServerName, StartedAt, State, TimeoutSeconds`. It is a guard and passes today; Step 4 proves it can fail. The file sits in `Portability`, with the other reflection guards: `MigrationBaselineTests.The_moved_folders_hold_no_xunit_file` fails on any xUnit file under `tests/Darkraise.Tests/Jobs`, and on a file in `Portability` that its `PortabilityFiles` list does not name.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~JobRecordClaimTests|FullyQualifiedName~JobRecordSurfaceTests|FullyQualifiedName~MigrationBaselineTests"`
Expected: the build fails with CS1061 or CS0117 naming `ClaimId`.

- [ ] **Step 3: Implement**

1. In `JobRecord`, after `CancellationRequestedAt`, add the two properties of C1, each with a `///` summary saying that the file store owns it and that it is internal so EF Core does not map it. Add `using System.Text.Json.Serialization;`.
2. Nothing else changes in `src`: no public member, no change to `JobStorageJsonContext` (it already lists `JobRecord`).
3. Add `"Portability/JobRecordSurfaceTests.cs"` to `PortabilityFiles` in `MigrationBaselineTests.cs`; nothing else in that file changes.

- [ ] **Step 4: Run test to verify it passes**

Run the command of Step 2. Expected: the three tests pass and every `MigrationBaselineTests` test passes (remove the new line from `PortabilityFiles` for one run to see `The_moved_folders_hold_no_xunit_file` name the new file, and put it back). Then make `ClaimId` `public` for one run of `FullyQualifiedName~JobRecordSurfaceTests`, see `Public_properties_are_exactly_the_twenty` fail, and restore `internal`.

- [ ] **Step 5: Probe EF Core and JSON against the real types (nothing of the probe is committed)**

1. In a new directory under `/var/tmp` (never inside the repository), create a console project (`net10.0`) with a `ProjectReference` to `src/Darkraise.Jobs.EFCore/Darkraise.Jobs.EFCore.csproj` and a `PackageReference` to `Microsoft.EntityFrameworkCore.Sqlite` at the version `Darkraise.Jobs.EFCore` resolves. Read `src/Darkraise.Jobs.EFCore/JobsDbContext.cs` and `Setup.cs` first and construct the context as `EfCoreJobStorage` does, through reflection where a member is not public.
2. Print the property names EF Core mapped for `JobRecord` (`context.Model.FindEntityType(typeof(JobRecord))!.GetProperties()`) and `context.Database.GenerateCreateScript()`. Expected: neither `ClaimId` nor `HeartbeatAt` appears in either. **If either appears, stop: decision 4 of the spec does not hold. Take the finding to the ruling seat and change nothing else.**
3. In the same project print `JsonSerializer.Serialize(new JobRecord { Id = "p", JobTypeName = "t" })` with default (reflection) options; the probe is another assembly, so it cannot set the internal `ClaimId`, and a null value is still written when the property is included. Add a second class library that declares `[JsonSerializable(typeof(JobRecord))] partial class ProbeContext : JsonSerializerContext` and build it with warnings shown. Note whether the output contains a `ClaimId` property (the default options write the name unchanged, `"ClaimId":null`), and whether the build reports SYSLIB1038 for the two properties.
4. Record the three results: `bash /root/.claude-alt/plugins/cache/darkraise/dforge/5.5.2/scripts/register set docs/dforge/registers/2026-12-06-jobs-reliability.md 7 planned --note "EF probe 2026-12-06: mapped=<names>; reflection JSON emits ClaimId: <yes|no>; SYSLIB1038 in a second assembly: <yes|no>"`. Delete the probe directory and run `dotnet build-server shutdown`.

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise/Jobs/JobRecord.cs tests/Darkraise.Core.Tests/Jobs/JobRecordClaimTests.cs tests/Darkraise.Tests/Portability/JobRecordSurfaceTests.cs tests/Darkraise.Tests/Testing/Platform/MigrationBaselineTests.cs
git add src/Darkraise/Jobs/JobRecord.cs tests/Darkraise.Core.Tests/Jobs/JobRecordClaimTests.cs tests/Darkraise.Tests/Portability/JobRecordSurfaceTests.cs tests/Darkraise.Tests/Testing/Platform/MigrationBaselineTests.cs
git add -f docs/dforge/registers/2026-12-06-jobs-reliability.md
git commit -m "feat(jobs): add internal claim fields to JobRecord"
```

### Task 2: Durable JSON file helper

**Files:**
- Create: `src/Darkraise/Jobs/Storage/DurableJsonFile.cs`
- Create: `src/Darkraise/Jobs/Storage/JobStorageCorruptedException.cs`
- Test: `tests/Darkraise.Core.Tests/Jobs/Storage/DurableJsonFileTests.cs` (create)

**Interfaces:**
- Consumes: nothing.
- Produces: C2, C3.

**Items:** 1

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

Every test works in its own directory under `Path.GetTempPath()`, deleted in `Dispose`, on a file named `jobs.json`, with `JobStorageJsonContext.Default.ListJobRecord`, the validator `list => list.All(j => j is not null && j.Id is not null)` unless a row says otherwise, and a recording `ISimpleLogger` (reuse the suite's if `rg -n ": ISimpleLogger" tests/Darkraise.Core.Tests` finds one, else a private nested class that keeps the warning texts). "Valid A" and "valid B" are two different one-job lists written with `WriteAsync`. All fail today because `DurableJsonFile` does not exist.

- `DurableJsonFileTests.cs::Read_returns_null_when_file_and_backup_are_missing` (unit): asserts `ReadAsync` returns null and creates no file.
- `DurableJsonFileTests.cs::Write_keeps_the_previous_content_as_backup` (unit, A9): given `WriteAsync(A)` then `WriteAsync(B)`, asserts `ReadAsync` returns B's job id, `jobs.json.bak` holds byte for byte what `jobs.json` held after the first write, and no `jobs.json.tmp` exists.
- `DurableJsonFileTests.cs::Write_output_starts_with_the_byte_order_mark` (unit): asserts the first three bytes of the written file are `EF BB BF` and the rest equals `JsonSerializer.SerializeToUtf8Bytes(value, typeInfo)`.
- `DurableJsonFileTests.cs::Read_loads_a_file_with_or_without_a_byte_order_mark` (unit): given the same JSON written once with and once without the mark, asserts both read the same job id.
- `DurableJsonFileTests.cs::Read_restores_a_missing_file_from_its_backup` (unit, A4): given only `jobs.json.bak` holding A, asserts the result is A, `jobs.json` holds the backup's bytes, the backup's bytes are unchanged, and exactly one warning was logged, equal to C2's missing-file text for these paths.
- `DurableJsonFileTests.cs::Read_restores_an_unreadable_file_and_keeps_its_bytes` (unit, A1): given `jobs.json` holding the bytes of `{ not json` and `jobs.json.bak` holding A, asserts the result is A, `jobs.json` equals the backup's bytes, the backup is unchanged, `jobs.json.corrupted-<h>` (C2's `<h>` computed in the test) holds the corrupt bytes, and exactly one warning equal to C2's unreadable-file text was logged.
- `DurableJsonFileTests.cs::Read_throws_and_changes_nothing_without_a_readable_backup` (unit, A2, A40): rows (no backup; backup holding `{ also not json`). Asserts three consecutive reads each throw `JobStorageCorruptedException` with `FilePath == <file>` and `PreservedCopyPath == <file>.corrupted-<h of the file>`, `jobs.json` is byte for byte unchanged, exactly one `jobs.json.corrupted-*` file exists; in the second row `jobs.json.bak.corrupted-<h of the backup>` holds the backup's bytes; the message equals C3's.
- `DurableJsonFileTests.cs::Read_throws_naming_the_backup_when_the_file_is_missing` (unit): given only an unreadable `jobs.json.bak`, asserts the exception's `FilePath` is `<file>.bak` and its `PreservedCopyPath` is `<file>.bak.corrupted-<h>`, which exists.
- `DurableJsonFileTests.cs::Two_corruptions_leave_two_kept_copies` (unit, A3): given two reads over two different corrupt contents with a valid backup, asserts two `jobs.json.corrupted-*` files exist, each holding its own bytes.
- `DurableJsonFileTests.cs::Content_the_store_never_writes_is_unreadable` (unit, A8): rows (a zero-length file; the text `null`; `[null]`; a list the validator rejects). With a valid backup each row restores A and keeps a corrupt copy; none returns an empty list or null.
- `DurableJsonFileTests.cs::Restart_empty_mode_removes_what_it_cannot_read` (unit, A6): given `RestartEmptyWhenUnrecoverable = true`, an unreadable file and an unreadable backup, asserts the result is null, neither `jobs.json` nor `jobs.json.bak` exists, both kept copies exist, and exactly one warning equal to C2's restart-empty text was logged.
- `DurableJsonFileTests.cs::An_access_error_is_not_corruption` (unit): given a directory created at the path `jobs.json`, asserts `ReadAsync` throws an exception that is not `JobStorageCorruptedException` (an `UnauthorizedAccessException` or `IOException`), and that no `*.corrupted-*` entry and no restore appear, also when a valid `jobs.json.bak` exists.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~DurableJsonFileTests"`
Expected: the build fails with CS0103 naming `DurableJsonFile`.

- [ ] **Step 3: Implement**

1. `JobStorageCorruptedException` as C3, with XML documentation on the type and each member.
2. `DurableJsonFile.WriteAsync`: serialise to UTF-8 bytes, write the mark and the bytes to `<file>.tmp` through a `FileStream`, call `Flush(flushToDisk: true)` when `options.Flush`, dispose the stream; when `<file>` exists move it to `<file>.bak` with `File.Move(file, bak, overwrite: true)`; then `File.Move(tmp, file)`. `File.Replace` is not used and a failed move is not retried (§3.1). The cancellation token is observed while the temporary file is written and never between the two moves, so a cancelled write leaves the main file as it was.
3. `DurableJsonFile.ReadAsync` implements read cases 1 to 5 of §3.1 exactly:
   - "Missing" is `FileNotFoundException` or `DirectoryNotFoundException` from opening the file; `File.Exists` is not used. Any other I/O or access error propagates.
   - "Unreadable" is a `JsonException`, a null result, or `isValid` returning false. Strip one leading byte order mark before deserialising.
   - Keeping a copy: write the unreadable bytes to `<that file>.corrupted-<h>` unless that name exists; an I/O error there propagates and nothing else changes.
   - A restore copies the backup's bytes to `<file>.tmp`, flushes them to disk, disposes the stream and calls `File.Move(tmp, file, overwrite: true)`; it never goes through `WriteAsync`, so the backup keeps its content.
   - With no readable backup: keep a copy of the unreadable backup too when there is one; then throw C3, or in restart-empty mode delete the file and the unreadable backup, log the restart-empty warning and return null.
4. Every stream is disposed before any move (Global Constraints, Windows).

- [ ] **Step 4: Run test to verify it passes**

Run the command of Step 2. Expected: every `DurableJsonFileTests` test passes on both hosts' filters (the class runs in `darkraise-core-tests`).

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Jobs/Storage/DurableJsonFile.cs src/Darkraise/Jobs/Storage/JobStorageCorruptedException.cs tests/Darkraise.Core.Tests/Jobs/Storage/DurableJsonFileTests.cs
git add src/Darkraise/Jobs/Storage/DurableJsonFile.cs src/Darkraise/Jobs/Storage/JobStorageCorruptedException.cs tests/Darkraise.Core.Tests/Jobs/Storage/DurableJsonFileTests.cs
git commit -m "feat(jobs): add a durable JSON file helper"
```

### Task 3: File store reads and writes through the helper

**Files:**
- Modify: `src/Darkraise/Jobs/Storage/FileJobStorage.cs`
- Modify: `src/Darkraise/Jobs/JobsRegistration.cs` and `src/Darkraise/Jobs/JobsBuilder.cs` (the two `new FileJobStorage(fileOptions)` calls)
- Test: `tests/Darkraise.Core.Tests/Jobs/Storage/FileJobStorageDurabilityTests.cs` (create)
- Test: `tests/Darkraise.Core.Tests/Jobs/JobsRegistrationTests.cs` (extend)

**Interfaces:**
- Consumes: C2, C3.
- Produces: C4 (the public logger constructor).

**Items:** 1

**Depends on:** Task 2

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

Each test uses its own directory and a `FileJobStorage` over it with the recording logger of Task 2 through the new two-argument constructor. "A job" is created with `CreateJobAsync` so the store itself wrote the files; a second `CreateJobAsync` gives `jobs.json` a backup holding the first state. Corrupt bytes are written with `File.WriteAllText` after the store's calls returned.

- `FileJobStorageDurabilityTests.cs::An_unreadable_file_is_restored_from_its_backup` (integration, A1, A5): rows (`jobs.json` read through `GetJobsByStateAsync(JobState.Enqueued)`; `recurring.json` read through `GetAllRecurringJobsAsync`). Given the file overwritten with `{ not json` and its `.bak` readable, asserts the operation returns the backup's records and not an empty list, the file parses to them again, one `<file>.corrupted-<16 hex digits>` file holds the corrupt bytes, and the backup still holds its content; fails today because the store returns an empty list.
- `FileJobStorageDurabilityTests.cs::An_unreadable_file_without_a_readable_backup_throws_on_every_operation` (integration, A2, A5, A40): rows for the two files. Given the file and its backup both overwritten with different invalid text, asserts `CreateJobAsync`, `GetJobAsync` and `FetchNextJobAsync` (for `recurring.json`: `UpsertRecurringJobAsync`, `GetRecurringJobAsync`, `GetAllRecurringJobsAsync`) each throw `JobStorageCorruptedException` whose `FilePath` is the file and whose `PreservedCopyPath` exists, the file is byte for byte unchanged after the three calls, exactly one kept copy of the file and one of the backup exist, and the message contains both `<file>` and `<file>.bak`; fails today because nothing throws and the next write persists an empty queue.
- `FileJobStorageDurabilityTests.cs::A_missing_file_is_restored_from_its_backup` (integration, A4): given `jobs.json` deleted and `jobs.json.bak` present, asserts the next read returns the backup's jobs and `jobs.json` exists; fails today because the store reads an empty queue.
- `FileJobStorageDurabilityTests.cs::Files_the_store_never_writes_are_unreadable` (integration, A8): rows for `jobs.json` (zero length; `null`; `[null]`; one record with `"id": null`; two records with one id), each with a readable backup. Asserts the read returns the backup's jobs and a kept copy exists; fails today because a zero-length file reads as empty and the duplicate row throws `ArgumentException` from `ToDictionary`.
- `FileJobStorageDurabilityTests.cs::An_unreadable_history_file_is_restored_from_its_backup` (integration, A7): given two history entries added (so `history/<id>.json.bak` holds one entry) and the file overwritten with invalid text, asserts `GetJobHistoryAsync` returns the backup's one entry, a kept copy holds the corrupt bytes and the backup is unchanged; fails today because history reads as empty.
- `FileJobStorageDurabilityTests.cs::An_unreadable_history_file_without_a_backup_restarts_empty` (integration, A6): given one history entry (no backup yet) and the file overwritten with invalid text, asserts `AddHistoryEntryAsync` does not throw, `GetJobHistoryAsync` then returns exactly the new entry, and `history/<id>.json.corrupted-<h>` holds the corrupt bytes; fails today because the kept copy has the fixed name `.corrupted`.
- `FileJobStorageDurabilityTests.cs::A_restore_is_reported_once` (integration, A10): asserts a restore from an unreadable `jobs.json` logs exactly one warning containing the file path, the kept copy's path and `The last change to the file is lost.`, and that a restore of a missing `jobs.json` logs exactly one warning containing the file path and not containing `last change`; fails today because the store has no logger.
- `FileJobStorageDurabilityTests.cs::Purging_a_job_deletes_its_history_file_and_backup` (integration, A11): given a `Deleted` job with two history entries, asserts `history/<id>.json.bak` exists before the purge, and after `PurgeJobsAsync` neither `history/<id>.json`, its `.bak` nor its `.tmp` exists; fails today on the first assertion, because no backup is written. Its second half is a guard for the new files: Step 4 proves it by leaving `DeleteHistoryFile` unchanged for one run.
- `JobsRegistrationTests.cs::The_file_store_reports_through_the_jobs_storage_logger` (integration): given a container with `AddLogging` capturing through a recording sink and `AddJobs().ConfigureFileStorage(...)` over a directory whose `jobs.json` is missing while its `.bak` exists, asserts resolving `IJobStorage` and reading logs one warning whose logger name is `Jobs.Storage`; add the same assertion for the default storage registration of `AddJobs`; fails today because the registrations pass no logger.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~FileJobStorageDurabilityTests|FullyQualifiedName~JobsRegistrationTests"`
Expected: the build fails on the two-argument constructor; after adding only that constructor, each new test fails as its contract says.

- [ ] **Step 3: Implement**

1. Add the public constructor `FileJobStorage(FileStorageOptions? options, ISimpleLogger? logger)` of C4 with XML documentation; the existing constructor calls it with null.
2. Replace the bodies of `ReadJobsAsync`, `WriteJobsAsync`, `ReadRecurringAsync`, `WriteRecurringAsync`, `ReadHistoryAsync` and `WriteHistoryAsync` with calls to `DurableJsonFile`: `Flush = true` for `jobs.json` and `recurring.json`, `Flush = false` and `RestartEmptyWhenUnrecoverable = true` for history files (spec decision 6); a null result becomes an empty dictionary or list. Validators: for jobs and recurring jobs, no null element, no null `Id`, no two records with one `Id`; for history, no null element. The `try`/`catch (JsonException)` blocks and the fixed `.corrupted` copies go.
3. `DeleteHistoryFile` also deletes `<history file>.bak` and `<history file>.tmp`, best effort as today. Kept `corrupted-*` copies are never deleted.
4. `JobsRegistration` and `JobsBuilder` pass `r.GetService<ISimpleLoggerFactory>()?.CreateLogger("Jobs.Storage")` as the logger.
5. Update the class's XML summary: a store file that cannot be read is restored from its backup or the operation throws `JobStorageCorruptedException`; it is never read as empty.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Jobs"`
Expected: every Jobs test passes, the existing `FileJobStorageTests` included. Before implementing Step 3.3, run `FullyQualifiedName~FileJobStorageDurabilityTests` once and see `Purging_a_job_deletes_its_history_file_and_backup` fail with the `.bak` left behind.

- [ ] **Step 5: Measure the cost of the flush on one test set**

Both figures come from the same tests and the same build, which differ only in the flush (spec §3.1). The timed command is `time TMPDIR=/var/tmp/jobs-flush dotnet tests/Darkraise.Core.Tests/bin/Debug/net10.0/darkraise-core-tests.dll --filter Darkraise.Tests.Jobs`, run three times, keeping the median wall-clock seconds; it must exit 0 each time.

1. `mkdir -p /var/tmp/jobs-flush`. In `FileJobStorage.cs` change the two `Flush = true` values (jobs and recurring jobs) to `false`, without committing, and build: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 900 tools/build.sh tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj`. Time the command: figure `<a>`, without the flush.
2. Put both values back to `true` (`git diff src/Darkraise/Jobs/Storage/FileJobStorage.cs` shows no `Flush = false`), build again with the same command, and time the command: figure `<b>`, with the flush.
3. Record both: `scripts/register set <register of C13> 1 planned --note "Jobs tests without the flush: <a> s; with it: <b> s (same tests, TMPDIR on /var/tmp, median of 3)"`. Remove `/var/tmp/jobs-flush` and run `dotnet build-server shutdown`.

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise/Jobs/Storage/FileJobStorage.cs src/Darkraise/Jobs/JobsRegistration.cs src/Darkraise/Jobs/JobsBuilder.cs tests/Darkraise.Core.Tests/Jobs/Storage/FileJobStorageDurabilityTests.cs tests/Darkraise.Core.Tests/Jobs/JobsRegistrationTests.cs
git add src/Darkraise/Jobs tests/Darkraise.Core.Tests/Jobs
git add -f docs/dforge/registers/2026-12-06-jobs-reliability.md
git commit -m "fix(jobs): restore a corrupt store file from backup"
```

### Task 4: Claims in the file store

**Files:**
- Modify: `src/Darkraise/Jobs/Storage/IJobStorage.cs`
- Modify: `src/Darkraise/Jobs/Storage/FileJobStorage.cs`
- Test: `tests/Darkraise.Core.Tests/Jobs/Storage/FileJobStorageClaimTests.cs` (create)

**Interfaces:**
- Consumes: C1, C4 (the logger constructor, which the internal one extends).
- Produces: C4 (the internal constructor), C5 (`RenewClaimAsync`, `RequeueAbandonedJobsAsync`), C6.

**Items:** 2, 3

**Depends on:** Task 1, Task 3

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

The store under test is `new FileJobStorage(options, null, clock)` with a `ManualClock`; `T` is the clock's `GetUtcNow().UtcDateTime` at the fetch. A "second store" is another instance over the same directory. All fail today because the internal constructor and the two methods do not exist; once those compile, each fails as stated.

- `FileJobStorageClaimTests.cs::Fetch_sets_a_new_claim_and_heartbeat` (integration): given two enqueued jobs fetched one after the other, asserts each fetched record has a non-null `ClaimId`, the two differ, `HeartbeatAt == StartedAt == T`, and `GetJobAsync` returns the same three values; fails because a fetch sets no claim.
- `FileJobStorageClaimTests.cs::An_update_under_a_stale_claim_is_refused` (integration, A20): given a job fetched (copy A), re-enqueued with `RequeueAbandonedJobsAsync(T)` and fetched again through a second store (copy B), asserts `UpdateJobAsync(A with State = Succeeded, JobState.Processing)` through a third, new store returns false and the persisted record is `Processing` with B's `ClaimId`; fails because the update compares only the state.
- `FileJobStorageClaimTests.cs::An_update_out_of_Processing_clears_the_claim` (integration): given B updated to `Succeeded`, asserts true and that the persisted `ClaimId` and `HeartbeatAt` are null.
- `FileJobStorageClaimTests.cs::An_update_that_stays_Processing_keeps_the_later_heartbeat` (integration): given a fetch at `T`, `RenewClaimAsync(fresh copy, T + 10 s)`, then `UpdateJobAsync` of the first copy (heartbeat `T`) with `CancellationRequestedAt` set and the state unchanged, asserts true and a persisted `HeartbeatAt` of `T + 10 s`.
- `FileJobStorageClaimTests.cs::Renew_writes_only_the_heartbeat` (integration): given a fetched job whose `CancellationRequestedAt` another caller set through a fresh read and update, asserts `RenewClaimAsync(fetched copy, T + 5 s)` returns true, the persisted `HeartbeatAt` and the copy's are `T + 5 s`, and the persisted `CancellationRequestedAt` is still set.
- `FileJobStorageClaimTests.cs::Renew_returns_false_once_the_claim_is_gone` (integration): rows (the job re-enqueued; re-enqueued and fetched again; deleted with `DeleteJobAsync`; updated to `Deleted` through a fresh read). Asserts false and that the stored record is unchanged by the call.
- `FileJobStorageClaimTests.cs::Requeue_takes_jobs_at_or_before_the_threshold` (integration, A13): given three `Processing` jobs with heartbeats `T - 1 s`, `T` and `T + 1 s`, asserts `RequeueAbandonedJobsAsync(T)` returns the first two, both stored as `Enqueued` with null `StartedAt`, `ServerName`, `CancellationRequestedAt`, `ClaimId` and `HeartbeatAt`, and the third unchanged.
- `FileJobStorageClaimTests.cs::A_file_written_before_the_claim_loads_and_requeues_by_StartedAt` (integration, A21): given a `jobs.json` written by the test with a byte order mark, one `Processing` record with `startedAt` an hour before `T` and no `claimId` or `heartbeatAt` property, asserts `GetJobAsync` returns it and `RequeueAbandonedJobsAsync(T)` re-enqueues it.
- `FileJobStorageClaimTests.cs::A_renewal_racing_a_requeue_ends_in_one_of_two_states` (integration, A36): 200 repetitions, each with a fresh job fetched at `T` and two stores; runs `RenewClaimAsync(copy, T + 2 h)` and `RequeueAbandonedJobsAsync(T + 1 h)` concurrently from two tasks released by one barrier. Asserts after each repetition either (renewal false and state `Enqueued`) or (renewal true, state `Processing`, `HeartbeatAt == T + 2 h`); never `Enqueued` after a renewal that returned true.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~FileJobStorageClaimTests"`
Expected: the build fails naming `RenewClaimAsync`; with the internal constructor and the two default interface methods added but nothing overridden, `Fetch_sets_a_new_claim_and_heartbeat` fails on the null `ClaimId`, and `An_update_under_a_stale_claim_is_refused` fails with the update returning true (the default `RequeueAbandonedJobsAsync` re-enqueues the job, and the update compares only the state).

- [ ] **Step 3: Implement**

1. `IJobStorage`: add `RenewClaimAsync` and `RequeueAbandonedJobsAsync` exactly as C5, with the default bodies C5 describes; the default body of `RequeueAbandonedJobsAsync` carries the comment that explains today's `job.CancellationRequestedAt = null` in `MaintenanceTask.SweepAbandonedJobsAsync`, copied with that assignment. Each one's XML documentation says what it does, what a store that does not override it does instead, that a store decorating another must forward it or silently fall back to the default, and that a store outside the `Darkraise` assembly cannot honour the claim before the EF Core bridge exists, because the claim fields are internal (§3.2).
2. `FileJobStorage`: add the internal constructor of C4 and keep a `TimeProvider` field; the public constructors pass `TimeProvider.System`.
3. `FetchNextJobAsync`, `UpdateJobAsync`: C6. In `UpdateJobAsync` normalise the caller's record before storing it (clear or merge the claim fields as C6 says) so the caller's copy and the file agree.
4. Override `RenewClaimAsync` and `RequeueAbandonedJobsAsync` as C5: each reads, decides and writes under one `StorageLock`, and writes the file only when something changed. Each passes its cancellation token on as the store's other methods do; a cancelled call leaves the file as it was (Task 2's write rule).
5. `JobClient.CancelAsync` and `DeleteAsync` are not changed: they read the record fresh, so they carry the current claim (§3.2).

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Jobs"`
Expected: every Jobs test passes.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Jobs/Storage/IJobStorage.cs src/Darkraise/Jobs/Storage/FileJobStorage.cs tests/Darkraise.Core.Tests/Jobs/Storage/FileJobStorageClaimTests.cs
git add src/Darkraise/Jobs/Storage tests/Darkraise.Core.Tests/Jobs/Storage
git commit -m "feat(jobs): claim and heartbeat in the file store"
```

### Task 5: Sweep decides in the store

**Files:**
- Modify: `src/Darkraise/Jobs/Server/MaintenanceTask.cs`
- Create: `tests/Darkraise.Core.Tests/Jobs/DefaultsOnlyStorage.cs`
- Test: `tests/Darkraise.Core.Tests/Jobs/Server/MaintenanceTaskTests.cs` (extend)

**Interfaces:**
- Consumes: C5 (`RenewClaimAsync`, `RequeueAbandonedJobsAsync`), C4 (the internal constructor).
- Produces: C7, C12 (`MaintenanceTask`'s internal constructor).

**Items:** 2

**Depends on:** Task 4

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Extend the test `tests/Darkraise.Core.Tests/Jobs/Server/MaintenanceTaskTests.cs::MaintenanceTaskTests`**

New facts in the existing class, with a `FileJobStorage` on a `ManualClock`, `AbandonedJobTimeout` of one hour and `now` read from the clock:

- `Sweep_keeps_a_job_renewed_within_the_timeout` (integration, A12): given a job fetched ten hours ago on the clock and renewed one minute ago, asserts after `SweepAbandonedJobsAsync(now, ...)` the job is `Processing` and its history gained no entry; fails today because the sweep decides from `StartedAt`.
- `Sweep_requeues_a_job_whose_heartbeat_is_older_than_the_timeout` (integration, A13): given a job fetched two hours ago and never renewed, asserts it is `Enqueued` with null `ClaimId` and `HeartbeatAt`, and has one history entry with `Reason` `Re-enqueued after being abandoned in Processing`. It passes on the code after Task 4 (C6 already clears the claim) and guards the rewritten loop's history entry; Step 4 proves it by leaving the history write out of the new loop for one run.
- `Sweep_writes_each_history_entry_on_its_own` (integration): given two abandoned jobs and a wrapping store (forwarding everything, C5's methods included) whose `AddHistoryEntryAsync` throws for the first job's id, asserts the sweep does not throw, both jobs are `Enqueued` and the second job has its history entry; fails today because the first failure ends the loop.
- `Sweep_over_a_store_with_default_methods_requeues_by_StartedAt` (integration, A26): given `new DefaultsOnlyStorage(fileStorage)` and a `Processing` job created with `StartedAt` two hours ago, asserts the sweep re-enqueues it and `RenewClaimAsync` on the wrapper returns true; fails today because `DefaultsOnlyStorage` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~MaintenanceTaskTests"`
Expected: with `DefaultsOnlyStorage` added (Step 3.1), `Sweep_keeps_a_job_renewed_within_the_timeout` fails with the job `Enqueued`.

- [ ] **Step 3: Implement**

1. `DefaultsOnlyStorage` as C7: one forwarding member per abstract member of `IJobStorage`, nothing else.
2. `MaintenanceTask`: add the internal constructor with a `TimeProvider`; the existing constructor passes `TimeProvider.System`; `RunPurgeAsync` and `RunSweepAsync` read `now` from it (their `Task.Delay` waits stay as they are).
3. `SweepAbandonedJobsAsync(now, cancellationToken)`: call `RequeueAbandonedJobsAsync(now - _options.AbandonedJobTimeout, cancellationToken)`; for each returned job write the warning and the history entry of today inside its own `try`, logging a failure with `_logger?.Error` and going on. The per-job assignments and their comment go with the loop: Task 4 already copied them into the default body of `RequeueAbandonedJobsAsync`.

- [ ] **Step 4: Run test to verify it passes**

Run the command of Step 2. Expected: every `MaintenanceTaskTests` test passes, the four existing ones included. Then remove the history write from the new loop for one run, see `Sweep_requeues_a_job_whose_heartbeat_is_older_than_the_timeout` fail on the missing entry, and put it back.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Jobs/Server/MaintenanceTask.cs tests/Darkraise.Core.Tests/Jobs/DefaultsOnlyStorage.cs tests/Darkraise.Core.Tests/Jobs/Server/MaintenanceTaskTests.cs
git add src/Darkraise/Jobs tests/Darkraise.Core.Tests/Jobs
git commit -m "fix(jobs): sweep abandoned jobs by heartbeat"
```

### Task 6: Executor checks every transition

**Files:**
- Modify: `src/Darkraise/Jobs/Server/JobExecutor.cs`
- Test: `tests/Darkraise.Core.Tests/Jobs/Server/JobExecutorClaimTests.cs` (create)

**Interfaces:**
- Consumes: C5, C6.
- Produces: the refused-transition warning of C10.

**Items:** 3

**Depends on:** Task 4

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

Setup as `JobShutdownWriteTests` (a `ServiceContainer` with the job types, a `JobRegistry` from `AddJobs().AddJob<T>()`, a `JobExecutor` over a `FileJobStorage` on a `ManualClock`, the recording logger). A "gated job" signals a `TaskCompletionSource` when its body starts and waits for a second one before it ends; a parent has one continuation created with `ContinueWithAsync` (`AwaitingParent`). "Second claim" means: `RequeueAbandonedJobsAsync(far future)` then `FetchNextJobAsync("server-2")` on the store while the body waits.

- `JobExecutorClaimTests.cs::A_stale_success_changes_nothing` (integration, A16): given a gated job under a second claim whose body then returns, asserts the stored job is `Processing` with the second claim's `ClaimId` and `ServerName == "server-2"`, its history has no `Succeeded` entry, the continuation is still `AwaitingParent`, and one warning equals C10's refused-transition text for this id and `Succeeded`; fails today because the stale worker writes `Succeeded` and enqueues the continuation.
- `JobExecutorClaimTests.cs::A_stale_failure_or_cancellation_changes_nothing` (integration, A17): rows (the body throws `InvalidOperationException`; the body observes its token after `JobCancellationSignal.TryCancel`). Under a second claim, asserts the stored `RetryCount` is unchanged, the history has no `Failed` or `Cancelled` entry and the continuation is still `AwaitingParent`; fails today because the failure is written.
- `JobExecutorClaimTests.cs::A_job_deleted_while_it_ran_stays_deleted` (integration, A18): given `JobClient.DeleteAsync` while the body waits, then the body returning, asserts the job is `Deleted`, its history has no `Succeeded` entry and the continuation is not `Enqueued`; fails today because the completion history is written and the continuation is enqueued.
- `JobExecutorClaimTests.cs::A_refused_shutdown_requeue_writes_no_history` (integration, A22): given a job whose body waits on its token, deleted by the client while it runs, then the shutdown token cancelled, asserts no history entry has the `Reason` `Re-enqueued due to server shutdown`; fails today because the entry is written unconditionally.
- `JobExecutorClaimTests.cs::A_continuation_cancelled_meanwhile_stays_cancelled` (integration, A28): given a wrapping store (forwarding everything, C5's methods included) that runs `JobClient.CancelAsync(continuation)` right after `GetContinuationsAsync` returns, and a parent that succeeds, asserts the continuation is `Cancelled` and has no history entry whose `Reason` is `Parent job '<parent id>' succeeded`; fails today because that entry is written although the update was refused.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~JobExecutorClaimTests"`
Expected: each test fails as its contract says; `A_stale_success_changes_nothing` already sees the stored state stay `Processing` (Task 4) and fails on the history entry and the continuation.

- [ ] **Step 3: Implement**

1. In `MarkSucceeded`, `MarkCancelled`, `MarkFailed`, `MarkUnregistered` and the shutdown `catch` block: when `UpdateJobAsync` returns false, log C10's refused-transition warning naming the state the method tried to write (with the suffix when a fresh `GetJobAsync` shows `Processing` with a null `ClaimId`) and return without writing history or touching continuations.
2. In `TriggerContinuationsAsync` and `FailContinuationsAsync`: when a continuation's update returns false, write no history entry and no log line for it, and go on to the next.
3. No other behaviour changes; the history, log and reason texts stay as they are.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Jobs"`
Expected: every Jobs test passes.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Jobs/Server/JobExecutor.cs tests/Darkraise.Core.Tests/Jobs/Server/JobExecutorClaimTests.cs
git add src/Darkraise/Jobs/Server/JobExecutor.cs tests/Darkraise.Core.Tests/Jobs/Server/JobExecutorClaimTests.cs
git commit -m "fix(jobs): refuse a completion from a stale worker"
```

### Task 7: Continuation chains fail as a whole

**Files:**
- Create: `src/Darkraise/Jobs/JobContinuations.cs`
- Modify: `src/Darkraise/Jobs/Server/JobExecutor.cs`
- Modify: `src/Darkraise/Jobs/Client/JobClient.cs` (`CancelAsync`, `DeleteAsync`)
- Modify: `src/Darkraise/Jobs/IJobClient.cs` (XML documentation only)
- Test: `tests/Darkraise.Core.Tests/Jobs/ContinuationChainTests.cs` (create)

**Interfaces:**
- Consumes: the checked updates of Task 6.
- Produces: C8.

**Items:** 5

**Depends on:** Task 6

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

A "chain" is a parent, a continuation `c1` of it and a continuation `c2` of `c1`, all created through `JobClient` over a `FileJobStorage`; the executor setup is Task 6's.

- `ContinuationChainTests.cs::A_parent_that_ends_badly_fails_the_whole_chain` (integration, A27): rows (the parent has `MaxRetries` 1 and its body throws; the parent is cancelled with `CancelAsync` while its gated body runs and then observes its token; the parent's type name is not in the registry). Asserts `c1` and `c2` are `Failed`, `c1`'s one new history entry has `Reason` `Parent job '<parent id>' permanently failed` and `c2`'s has `Parent job '<c1 id>' permanently failed`, and no job is `AwaitingParent`; fails today because `c2` stays `AwaitingParent`.
- `ContinuationChainTests.cs::Cancelling_a_parent_that_is_not_running_fails_its_chain` (integration, A29): rows (parent `Enqueued`; parent `Scheduled`). Asserts `CancelAsync` returns true and `c1` and `c2` are `Failed` with the reasons above; fails today because both stay `AwaitingParent`.
- `ContinuationChainTests.cs::Deleting_a_parent_fails_its_chain_in_every_state` (integration, A29, A18): rows (`Enqueued`; `Scheduled`; `Failed` with a retry pending; `Processing` with a gated body that returns afterwards). Asserts `DeleteAsync` returns true, `c1` and `c2` are `Failed`, and in the `Processing` row the parent is still `Deleted` after its body returned; fails today because both continuations stay `AwaitingParent`.
- `ContinuationChainTests.cs::A_continuation_that_left_AwaitingParent_is_not_touched` (integration): given `c1` moved to `Enqueued` by a direct store update before the parent fails permanently, asserts `c1` stays `Enqueued` with no `Failed` history entry and `c2` stays `AwaitingParent`; it passes today for `c1` and pins that the walk descends only below a continuation it failed itself.
- `ContinuationChainTests.cs::Requeueing_a_cancelled_parent_does_not_revive_its_continuations` (integration): given a parent cancelled while `Enqueued` and then requeued with `RequeueAsync`, asserts `c1` is still `Failed`; fails today because `c1` is still `AwaitingParent`.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~ContinuationChainTests"`
Expected: the first three tests and the last fail with `c2` (or `c1`) `AwaitingParent`.

- [ ] **Step 3: Implement**

1. `JobContinuations.FailChainAsync` as C8: an iterative walk (a queue of parent ids starting with `parentJobId`, no recursion). For each parent read `GetContinuationsAsync` (it returns only `AwaitingParent` jobs); fail each as C8 says with `UpdateJobAsync(continuation, JobState.AwaitingParent)`; when the update returns false skip it without history and without descending; otherwise write the history entry, log the warning `FailContinuationsAsync` logs today and enqueue the continuation's id.
2. `JobExecutor`: `FailContinuationsAsync` is removed; `MarkCancelled`, `MarkFailed` (permanent failure only) and `MarkUnregistered` call `JobContinuations.FailChainAsync(_storage, job.Id, _options.ServerName, _logger, now)` after their own update was applied.
3. `JobClient.CancelAsync`: in the branch for a job that is not `Processing`, call `FailChainAsync` after the history entry. `JobClient.DeleteAsync`: call it after the history entry, whatever state the job had. `CancelAsync` passes the server name and the `now` its history entry already uses. `DeleteAsync` has neither today: it passes `serverName: null`, as its history entry carries none, and one `now` read from `DateTime.UtcNow` at the start of the method and used for `CompletedAt`, the history entry and the chain. The `Processing` branch of `CancelAsync` is unchanged: the executor fails the chain when the job ends `Cancelled`.
4. Update the XML documentation of `IJobClient.CancelAsync`, `DeleteAsync` and `RequeueAsync`: continuations below the job end `Failed`, and a requeue does not bring them back (§3.5).

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Jobs"`
Expected: every Jobs test passes; an existing test that expected a continuation to keep waiting after a client cancel or delete is updated to the new outcome and named in the task's ledger line.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Jobs/JobContinuations.cs src/Darkraise/Jobs/Server/JobExecutor.cs src/Darkraise/Jobs/Client/JobClient.cs src/Darkraise/Jobs/IJobClient.cs tests/Darkraise.Core.Tests/Jobs/ContinuationChainTests.cs
git add src/Darkraise/Jobs tests/Darkraise.Core.Tests/Jobs
git commit -m "fix(jobs): fail whole continuation chains"
```

### Task 8: Cancellation signal keeps a re-run's registration

**Files:**
- Modify: `src/Darkraise/Jobs/IJobCancellationSignal.cs`
- Modify: `src/Darkraise/Jobs/JobCancellationSignal.cs`
- Test: `tests/Darkraise.Core.Tests/Jobs/JobCancellationSignalTests.cs` (extend)

**Interfaces:**
- Consumes: nothing.
- Produces: C9.

**Items:** 3

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Extend the test `tests/Darkraise.Core.Tests/Jobs/JobCancellationSignalTests.cs::JobCancellationSignalTests`**

- `Unregister_with_an_older_source_keeps_the_newer_registration` (unit): given `Register("j", a)`, `Register("j", b)` and `Unregister("j", a)`, asserts `TryCancel("j")` returns true and `b.IsCancellationRequested`; fails today because the two-argument `Unregister` does not exist.
- `Unregister_with_its_own_source_removes_the_registration` (unit): given `Register("j", a)` and `Unregister("j", a)`, asserts `TryCancel("j")` returns false.
- `The_default_two_argument_Unregister_removes_by_id` (unit): given a test `IJobCancellationSignal` that implements only the three members of today and records calls, asserts calling `Unregister("j", a)` through the interface calls its `Unregister("j")` once.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~JobCancellationSignalTests"`
Expected: the build fails with CS1501 on `Unregister` with two arguments.

- [ ] **Step 3: Implement**

1. `IJobCancellationSignal`: add the default method of C9 with XML documentation saying that it removes only the caller's own registration, and why (a stale execution and the re-run of the same job can be alive in one process).
2. `JobCancellationSignal`: override it with `_running.TryRemove(new KeyValuePair<string, CancellationTokenSource>(jobId, cancellationTokenSource))`, with the null checks its other members have.

- [ ] **Step 4: Run test to verify it passes**

Run the command of Step 2. Expected: every `JobCancellationSignalTests` test passes.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Jobs/IJobCancellationSignal.cs src/Darkraise/Jobs/JobCancellationSignal.cs tests/Darkraise.Core.Tests/Jobs/JobCancellationSignalTests.cs
git add src/Darkraise/Jobs/IJobCancellationSignal.cs src/Darkraise/Jobs/JobCancellationSignal.cs tests/Darkraise.Core.Tests/Jobs/JobCancellationSignalTests.cs
git commit -m "fix(jobs): unregister only the caller's cancel source"
```

### Task 9: Executor renews its claim

**Files:**
- Modify: `src/Darkraise/Jobs/Server/JobExecutor.cs`
- Modify: `tests/Darkraise.Core.Tests/Jobs/Server/JobShutdownWriteTests.cs` (`CancelAfterFetchStorage`) and `tests/Darkraise.Core.Tests/Jobs/Server/JobServerRegistryTests.cs` (`ProbeStorage`): forward `RenewClaimAsync` and `RequeueAbandonedJobsAsync`
- Create: `tests/Darkraise.Core.Tests/Jobs/Server/RenewalProbeStorage.cs`
- Test: `tests/Darkraise.Core.Tests/Jobs/Server/JobExecutorRenewalTests.cs` (create)

**Interfaces:**
- Consumes: C5, C6, C9, C12 (`MaintenanceTask`'s sweep), the checked transitions of Task 6.
- Produces: C10 (the constructor, `ExecuteAsync` with `abandonToken`, the renewal token, the lost-claim warning), C14.

**Items:** 2, 3

**Depends on:** Task 5, Task 6, Task 8

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

Setup: a `FileJobStorage` and a `JobExecutor` on one `ManualClock`, `AbandonedJobTimeout` of one hour (so the renewal interval is 15 minutes), a `JobCancellationSignal`, the recording logger, and `RenewalProbeStorage` (C14) around the store; the executor and the client work through the probe. The executor's renewal `Task.Delay` is the only timer on the clock in this file. Read `ManualClock.cs` (`Advance`, `AdvanceWhenArmedAsync`, `Armed`) before writing the harness. Three rules hold in every test below:

- "Advance one interval" is the private helper `AdvanceOneIntervalAsync`: `await clock.AdvanceWhenArmedAsync(TimeSpan.FromMinutes(15))`, then `await probe.RenewalCompleted(++n)`. It waits for the renewal timer to be armed before it moves the time, and for the renewal's store call to have returned before the test reads the store (Global Constraints).
- `WaitArmedAsync` is `clock.AdvanceWhenArmedAsync(TimeSpan.Zero)`: it waits for the renewal timer without moving the time.
- A test awaits the `ExecuteAsync` task before it asserts on what the executor wrote or logged when the body ended.

A "gated job" is Task 6's. Where two executions of one job need different bodies, the job type takes each body from a queue of delegates the test fills.

- `JobExecutorRenewalTests.cs::A_long_body_runs_exactly_once` (integration, A14): given a gated job, and a `MaintenanceTask` over the same store and clock: twelve times (three hours) advances one interval, calls `SweepAbandonedJobsAsync(clock now)` and asserts `FetchNextJobAsync` returns null; then releases the body and awaits `ExecuteAsync`. Asserts the body ran once and the job is `Succeeded`; fails today because the executor arms no renewal timer, so the first `AdvanceWhenArmedAsync` throws `TimeoutException` (`No timer was armed.`) after its 3 seconds. Step 4 proves the sweep assertion on its own.
- `JobExecutorRenewalTests.cs::A_lost_claim_cancels_the_body_and_writes_nothing` (integration, A15): given a job with a continuation whose body awaits its token: after the body's start signal, `RequeueAbandonedJobsAsync(far future)` on the store, one interval advanced, `ExecuteAsync` awaited. Asserts the body's token was cancelled, the stored job is still `Enqueued` with the history it had after the fetch, the continuation is `AwaitingParent`, and one warning equals C10's lost-claim text; fails today because nothing renews and the body is never cancelled (the helper throws `TimeoutException`).
- `JobExecutorRenewalTests.cs::A_renewal_that_throws_is_tried_again` (integration): given `OnRenew` throwing `IOException` on its first call and forwarding to the inner store afterwards, a gated job and two intervals advanced, asserts the stored `HeartbeatAt` is the clock's time at the second advance, the body's end signal is not completed and no lost-claim warning was logged; then releases the body, awaits `ExecuteAsync` and asserts `Succeeded`.
- `JobExecutorRenewalTests.cs::No_renewal_runs_when_the_timeout_is_not_positive` (unit): given `AbandonedJobTimeout = TimeSpan.Zero` and a gated job, asserts `clock.Armed == 0` once the body signalled its start; then releases the body, awaits `ExecuteAsync` and asserts the job is `Succeeded` and `probe.RenewalCompleted(1)` is not completed. It is a guard for the new loop and passes before it exists; Step 4 proves it can fail.
- `JobExecutorRenewalTests.cs::Cancelling_a_running_job_still_ends_it_cancelled` (integration, A19): given `JobClient.CancelAsync` on the running job whose body observes its token, `ExecuteAsync` awaited, asserts the call returned true, the job ends `Cancelled` and its last history entry has `Reason` `Cancelled by request`; it passes today and pins that the claim leaves this path alone.
- `JobExecutorRenewalTests.cs::Cancel_reaches_the_rerun_after_the_stale_execution_ended` (integration, A37): given execution 1 of a job whose body ignores its token until released; `RequeueAbandonedJobsAsync(far future)` and one interval advanced (execution 1 lost its claim); the job fetched again with `FetchNextJobAsync` and execution 2 started on the same executor with a body that awaits its token, its start signal awaited; execution 1 released and its `ExecuteAsync` awaited; then `JobClient.CancelAsync(id)` and execution 2's `ExecuteAsync` awaited. Asserts execution 2's token was cancelled and the job ends `Cancelled`; fails today because execution 1's `Unregister` removes execution 2's registration.
- `JobExecutorRenewalTests.cs::A_claimless_Processing_record_names_an_older_server` (integration, A38): given a running job whose body awaits its token; after its start signal and `WaitArmedAsync` the test removes the `claimId` and `heartbeatAt` properties from `jobs.json` (read the text, drop the two properties, write it back with the byte order mark); then one interval advanced and `ExecuteAsync` awaited. Asserts one warning starts with C10's lost-claim text and ends with C10's suffix.
- `JobExecutorRenewalTests.cs::A_renewal_result_after_the_stop_is_ignored` (integration): given a gated job and `OnRenew` set to a call that completes a `held` signal, waits until the token it received is cancelled and then returns false; `clock.AdvanceWhenArmedAsync(15 minutes)` and `held` awaited (the renewal is in flight); the body released and `ExecuteAsync` awaited. Asserts the job is `Succeeded` and no lost-claim warning was logged. The token is the sync point: only the executor's stop request cancels it here (C10), so the false result cannot arrive before the stop, and no sleep is needed. A hang in this test means the executor did not pass the renewal token to `RenewClaimAsync`. Fails before this task because there is no renewal (`AdvanceWhenArmedAsync` throws `TimeoutException`).
- `JobExecutorRenewalTests.cs::Renewal_outlives_the_shutdown_token_and_stops_at_the_abandon_token` (integration): given a body that ignores cancellation until released, the shutdown token cancelled and one interval advanced: asserts the stored `HeartbeatAt` is the clock's time. Then `WaitArmedAsync`, the abandon token cancelled: asserts `clock.Armed == 0`. Then two plain `clock.Advance(15 minutes)`: asserts `probe.RenewalCompleted(2)` is not completed and `HeartbeatAt` did not move. The body is released and `ExecuteAsync` awaited at the end.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~JobExecutorRenewalTests"`
Expected: the build fails on the constructor's `TimeProvider` argument. With `RenewalProbeStorage` written and only the two parameters added to the executor, `A_long_body_runs_exactly_once` fails at its first advance with `TimeoutException` (`No timer was armed.`): nothing arms a renewal timer, and `AdvanceWhenArmedAsync` gives up after 3 seconds, so the run does not hang. The other tests that advance an interval fail the same way; `Cancelling_a_running_job_still_ends_it_cancelled` and `No_renewal_runs_when_the_timeout_is_not_positive` pass, as their contracts say.

- [ ] **Step 3: Implement**

1. Constructor and `ExecuteAsync` signature as C10. `JobWorker` and `JobServer` compile unchanged, because both new parameters are optional.
2. Renewal: when `_options.AbandonedJobTimeout > TimeSpan.Zero`, start a loop once the cancellation-before-execution check and the registry lookup are done and the body is about to run: `await Task.Delay(AbandonedJobTimeout / 4, _timeProvider, renewalToken)`, then `RenewClaimAsync(job, _timeProvider.GetUtcNow().UtcDateTime, renewalToken)`. `renewalToken` is C10's renewal token: its source is linked to `abandonToken` only, never to the shutdown token (§3.2), and the stop request of item 3 cancels it. The loop is an async method called directly, not through `Task.Run`, so its first `Task.Delay` is armed before the body is invoked.
   - A renewal that returns false, observed before the stop below was requested: mark the claim lost, log C10's lost-claim warning (with the suffix when it applies), cancel `jobCts` and end the loop.
   - A renewal that throws while the renewal token is not cancelled: log it with `_logger?.Error` and go on to the next interval. An `OperationCanceledException` once the token is cancelled ends the loop without a log line.
3. When the body has ended, on every path (returned, threw, cancelled): request the stop of the renewal loop by cancelling the renewal source, await the loop, and ignore a false result that arrives after the request. Then, when the claim was marked lost, write nothing (no update, no history, no continuation change) and return; otherwise take the outcome paths of today. The lost-claim check comes before the cancellation `catch` filters decide, since a lost claim cancels `jobCts`.
4. The `finally` block calls `_cancellationSignal?.Unregister(job.Id, jobCts)` (C9).
5. The two existing test wrappers forward `RenewClaimAsync` and `RequeueAbandonedJobsAsync` to their inner store.
6. `RenewalProbeStorage` as C14, written before the tests that use it.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Jobs"`
Expected: every Jobs test passes. Run `JobExecutorRenewalTests` five more times with its own filter; a test that fails once in those runs is a defect of the harness or the executor and is fixed, not retried. Then two proofs, each for one run of the named test and each put back afterwards: make `FileJobStorage.RenewClaimAsync` return true without writing, and see `A_long_body_runs_exactly_once` fail at the fourth advance with `FetchNextJobAsync` returning the job (four 15-minute advances bring `abandonedBefore` to the fetch-time heartbeat, and C5 sweeps at or before it); remove the executor's `> TimeSpan.Zero` check, and see `No_renewal_runs_when_the_timeout_is_not_positive` fail.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Jobs/Server/JobExecutor.cs tests/Darkraise.Core.Tests/Jobs/Server/JobExecutorRenewalTests.cs tests/Darkraise.Core.Tests/Jobs/Server/RenewalProbeStorage.cs tests/Darkraise.Core.Tests/Jobs/Server/JobShutdownWriteTests.cs tests/Darkraise.Core.Tests/Jobs/Server/JobServerRegistryTests.cs
git add src/Darkraise/Jobs/Server/JobExecutor.cs tests/Darkraise.Core.Tests/Jobs/Server
git commit -m "fix(jobs): renew the claim while a job runs"
```

### Task 10: Recurring occurrences fire once

**Files:**
- Modify: `src/Darkraise/Jobs/Storage/IJobStorage.cs`, `src/Darkraise/Jobs/Storage/FileJobStorage.cs`
- Modify: `src/Darkraise/Jobs/Server/RecurringJobScheduler.cs`
- Modify: `src/Darkraise/Jobs/Client/JobClient.cs` (`TriggerRecurringAsync`)
- Modify, to forward `TryAdvanceRecurringJobAsync`: `tests/Darkraise.Core.Tests/Jobs/Server/JobShutdownWriteTests.cs` (`CancelAfterFetchStorage`), `tests/Darkraise.Core.Tests/Jobs/Server/JobServerRegistryTests.cs` (`ProbeStorage`), `tests/Darkraise.Core.Tests/Jobs/Server/MaintenanceTaskTests.cs` (Task 5's wrapper), `tests/Darkraise.Core.Tests/Jobs/Server/JobExecutorClaimTests.cs` (Task 6's wrapper) and `tests/Darkraise.Core.Tests/Jobs/Server/RenewalProbeStorage.cs` (C14)
- Test: `tests/Darkraise.Core.Tests/Jobs/Server/RecurringJobSchedulerTests.cs` (create)

**Interfaces:**
- Consumes: C7, C14 (it gains a forward), the durable store of Task 3.
- Produces: C5 (`TryAdvanceRecurringJobAsync`), C11.

**Items:** 4

**Depends on:** Task 3, Task 5, Task 6, Task 9

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

Setup: a recurring job added through `JobClient.AddRecurringAsync` with a cron expression of every minute, then its `NextExecutionAt` set to `due` (a fixed UTC instant) through `UpsertRecurringJobAsync`; `now = due + 1 s`; schedulers are `new RecurringJobScheduler(storage, options, logger, registry)`; an `InterleavingStorage` (private to the test file, forwarding everything, C5's three methods included) runs a callback once, right after a named method returns.

- `RecurringJobSchedulerTests.cs::Two_schedulers_fire_a_due_occurrence_once` (integration, A23): given scheduler 1 over an `InterleavingStorage` that runs `scheduler2.RunOnceAsync(now)` (scheduler 2 over a second `FileJobStorage` on the same directory) right after scheduler 1's `GetAllRecurringJobsAsync` returned, asserts exactly one job with that `RecurringJobId` exists afterwards and the stored `NextExecutionAt` is the cron's next occurrence after `now`; fails today because both schedulers create a job.
- `RecurringJobSchedulerTests.cs::A_recurring_job_removed_before_the_advance_stays_removed` (integration, A24): given the callback calling `RemoveRecurringAsync`, asserts `GetRecurringJobAsync` returns null afterwards and no job was created; fails today because the upsert recreates it and a job is created.
- `RecurringJobSchedulerTests.cs::A_trigger_that_read_before_the_advance_keeps_it` (integration, A25): given a `JobClient` over an `InterleavingStorage` that runs one scheduler pass right after the client's `GetRecurringJobAsync` returned, then `TriggerRecurringAsync` finishing, asserts the stored `NextExecutionAt` is the scheduler's advanced value, a second scheduler pass at the same `now` creates no job, and exactly two jobs exist (the scheduler's and the trigger's); fails today because the trigger writes `due` back and the second pass fires again.
- `RecurringJobSchedulerTests.cs::A_trigger_does_not_move_LastExecutedAt_back` (integration): given the interleaved scheduler pass running at an instant later than the trigger's own `now` (the scheduler's `now` argument is `DateTime.UtcNow.AddHours(1)` with `due` before it), asserts the stored `LastExecutedAt` and `LastJobId` are the scheduler's.
- `RecurringJobSchedulerTests.cs::TryAdvance_is_refused_when_the_record_moved_or_is_gone` (integration): rows (persisted `NextExecutionAt` differs from the expected one; the recurring job was deleted). Asserts `FileJobStorage.TryAdvanceRecurringJobAsync` returns false and the stored record is unchanged or still absent; a matching expectation returns true and stores the record.
- `RecurringJobSchedulerTests.cs::A_store_with_default_methods_still_fires_and_completes` (integration, A26): given `new DefaultsOnlyStorage(fileStorage)`, asserts one scheduler pass creates one job and advances `NextExecutionAt`, and a `JobExecutor` over the same wrapper runs that job to `Succeeded`.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~RecurringJobSchedulerTests"`
Expected: the build fails naming `RunOnceAsync`; with `RunOnceAsync` extracted and the default method added, `Two_schedulers_fire_a_due_occurrence_once` fails with two jobs.

- [ ] **Step 3: Implement**

1. `IJobStorage.TryAdvanceRecurringJobAsync` as C5, documented like the two methods of Task 4. `FileJobStorage` overrides it under its lock.
2. `RecurringJobScheduler`: extract the loop's body into `RunOnceAsync(now, cancellationToken)` (C11); the loop calls it with `DateTime.UtcNow`. In `EnqueueRecurringJobAsync` remember the `NextExecutionAt` that was read before changing the record, replace the upsert by `TryAdvanceRecurringJobAsync(recurring, thatValue)`, and on false return without creating a job or a history entry. The order stays "advance, then create" (§3.4).
3. `JobClient.TriggerRecurringAsync`: create the job and its history entry as today. Then loop: set `LastJobId` and `LastExecutedAt` on the record in hand and call `TryAdvanceRecurringJobAsync(record, record.NextExecutionAt)` without changing `NextExecutionAt`; on false read the record again, stop when it is gone, stop without writing when its `LastExecutedAt` is later than this trigger's `now`, otherwise repeat with the fresh record.
4. Each of the five test wrappers under Files forwards the new method (Global Constraints); `DefaultsOnlyStorage` does not. `rg -n ": IJobStorage" tests/Darkraise.Core.Tests` lists every wrapper: one that is missing from Files gets the forward too and is named in the ledger line.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Jobs"`
Expected: every Jobs test passes.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Jobs/Storage/IJobStorage.cs src/Darkraise/Jobs/Storage/FileJobStorage.cs src/Darkraise/Jobs/Server/RecurringJobScheduler.cs src/Darkraise/Jobs/Client/JobClient.cs tests/Darkraise.Core.Tests/Jobs/Server/RecurringJobSchedulerTests.cs tests/Darkraise.Core.Tests/Jobs/Server/JobShutdownWriteTests.cs tests/Darkraise.Core.Tests/Jobs/Server/JobServerRegistryTests.cs tests/Darkraise.Core.Tests/Jobs/Server/MaintenanceTaskTests.cs tests/Darkraise.Core.Tests/Jobs/Server/JobExecutorClaimTests.cs tests/Darkraise.Core.Tests/Jobs/Server/RenewalProbeStorage.cs
git add src/Darkraise/Jobs tests/Darkraise.Core.Tests/Jobs
git commit -m "fix(jobs): fire a recurring occurrence once"
```

### Task 11: Bounded shutdown

**Files:**
- Modify: `src/Darkraise/Jobs/JobsOptions.cs`
- Modify: `src/Darkraise/Jobs/Server/JobServer.cs`, `src/Darkraise/Jobs/Server/JobWorker.cs`
- Test: `tests/Darkraise.Core.Tests/Jobs/Server/JobServerShutdownTests.cs` (create)
- Test: `tests/Darkraise.Core.Tests/Jobs/JobsOptionsTests.cs` (create, or extend if it exists)

**Interfaces:**
- Consumes: C10 (`abandonToken`, the executor's `TimeProvider`), C12 (`MaintenanceTask`'s internal constructor), C4 (the store's internal constructor), C14.
- Produces: C12 (`ShutdownTimeout`, `JobServer`'s internal constructor, `JobWorker`'s members).

**Items:** 6

**Depends on:** Task 9

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

Setup: a real `JobServer` built with the internal constructor of C12 over a `RenewalProbeStorage` (C14) around a `FileJobStorage`, the server and the store on one `ManualClock`; `PollingInterval` of 10 milliseconds (the workers poll in real time and the test waits for a job's "started" signal, never for a duration); `ShutdownTimeout` of 30 seconds and `AbandonedJobTimeout` of one hour unless a test says otherwise; a recording logger that also gives a signal, `Task WarningLogged(string text)`, completed when a warning with exactly that text is logged. An "ignoring job" signals its start and returns only when the test releases it; an "observing job" signals its start and awaits its token.

The clock carries one timer for each running job (its renewal, Task 9) and, during a bounded `StopAsync`, the stop's timeout; the server's polling, scheduler and maintenance loops stay on real time. So `AdvanceWhenArmedAsync` cannot tell the stop's timer from a renewal's: `WaitForArmedAsync(count)` is the private polling helper of Global Constraints (it waits until `clock.Armed >= count`), and a test waits for the count it names before it advances.

- `JobServerShutdownTests.cs::Stop_returns_at_the_timeout_when_a_job_ignores_cancellation` (integration, A30): given an ignoring job running and `WaitForArmedAsync(1)` (its renewal), `StopAsync` started without awaiting it, `WaitForArmedAsync(2)` (the stop's timeout is armed too), then `clock.Advance(30 seconds)`: asserts `StopAsync` completes, the job is `Processing`, one warning equals C12's text for its id with `30`, and `IsRunning` is false; fails today because `StopAsync` never returns.
- `JobServerShutdownTests.cs::Stop_returns_early_when_jobs_observe_cancellation` (integration, A31): given two observing jobs running, asserts `StopAsync` completes with `clock.Elapsed` unchanged, and both jobs are `Enqueued` with a history entry whose `Reason` is `Re-enqueued due to server shutdown`.
- `JobServerShutdownTests.cs::An_abandoned_job_is_swept_and_its_late_return_changes_nothing` (integration, A32): after the situation of the first test, advances the clock by one hour and one second with `clock.Advance` and calls `MaintenanceTask.SweepAbandonedJobsAsync(clock now)`; asserts the job is `Enqueued`. Then releases the abandoned body, awaits `probe.UpdateReturned(id, JobState.Succeeded)` and asserts its result is false, then awaits `WarningLogged` for C10's refused-transition text for this id and `Succeeded`, the last thing the executor does on that path. Only then asserts the job is still `Enqueued` and has no `Succeeded` history entry, so the read cannot come before the executor's write.
- `JobServerShutdownTests.cs::Start_after_a_timed_out_stop_runs_new_jobs` (integration, A33): after a timed-out stop, calls `StartAsync`, enqueues a new job, awaits its "started" signal and then `probe.UpdateReturned(newId, JobState.Succeeded)`; asserts that result is true and the stored job is `Succeeded`; the first job's body is released at the end of the test.
- `JobServerShutdownTests.cs::The_claim_is_renewed_while_stop_waits` (integration, A39): given `ShutdownTimeout = Timeout.InfiniteTimeSpan` (the stop then arms no timer, so the renewal's is the clock's only one), an ignoring job and `StopAsync` started: five times `clock.AdvanceWhenArmedAsync(15 minutes)`, `await probe.RenewalCompleted(++n)`, `SweepAbandonedJobsAsync(clock now)` and the assertion that the job is `Processing`. Then releases the body and asserts `StopAsync` completes and the job is `Succeeded`.
- `JobsOptionsTests.cs::ShutdownTimeout_accepts_only_usable_values` (unit, A34): asserts the default is `TimeSpan.FromSeconds(30)`; that `TimeSpan.Zero`, `Timeout.InfiniteTimeSpan` and `TimeSpan.FromMilliseconds(4294967294)` are accepted; and that `TimeSpan.FromMilliseconds(-2)`, `TimeSpan.FromSeconds(-1)` and `TimeSpan.FromMilliseconds(4294967295)` each throw `ArgumentOutOfRangeException` from the setter; fails today because the property does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~JobServerShutdownTests|FullyQualifiedName~JobsOptionsTests"`
Expected: the build fails naming `ShutdownTimeout`. Do not run the first test against the old `StopAsync` with only the property added: it would hang until the run's timeout.

- [ ] **Step 3: Implement**

1. `JobsOptions.ShutdownTimeout` with a backing field and the setter validation of §3.6 (A34's values), documented: what happens to a job still running at the timeout, and that `Timeout.InfiniteTimeSpan` restores the unbounded wait.
2. `JobWorker`: `Start(cancellationToken, abandonToken)` passes `abandonToken` to `JobExecutor.ExecuteAsync`; `CurrentJobId` is set before `ExecuteAsync` and cleared after it (a `volatile` field).
3. `JobServer`: the internal constructor of C12 (the two existing constructors pass `TimeProvider.System`); `StartAsync` creates an abandon `CancellationTokenSource` per start and passes the `TimeProvider` to the `JobExecutor` and the `MaintenanceTask`.
4. `StopAsync`: cancel as today; build one task from every worker's `WaitAsync`, the poller, the scheduler, the maintenance task and the scan task; wait for it for at most `ShutdownTimeout` on the `TimeProvider` (`Task.WaitAsync(timeout, timeProvider)`; zero checks completion without waiting; infinite awaits it). When everything ended, dispose the cancellation sources as today. When the time is up: log C12's warning for each worker whose `CurrentJobId` is not null, cancel the abandon source, do not dispose either source (an abandoned worker still holds its tokens), reset the fields and `_starting` as the normal path does, and return. `IsRunning` is false on both paths.
5. `DisposeAsync` and `Dispose` keep going through `StopAsync` and are bounded with it.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Jobs"`
Expected: every Jobs test passes. Run `JobServerShutdownTests` five more times with its own filter; a single failure is fixed, not retried. Confirm with `ps` that no `darkraise-core-tests` or `Darkraise.Tests` process of yours is left.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Jobs/JobsOptions.cs src/Darkraise/Jobs/Server/JobServer.cs src/Darkraise/Jobs/Server/JobWorker.cs tests/Darkraise.Core.Tests/Jobs/Server/JobServerShutdownTests.cs tests/Darkraise.Core.Tests/Jobs/JobsOptionsTests.cs
git add src/Darkraise/Jobs tests/Darkraise.Core.Tests/Jobs
git commit -m "fix(jobs): bound StopAsync with ShutdownTimeout"
```

### Task 12: Documentation, flush cost and CI

**Files:**
- Modify: `CLAUDE.md` (the sections "Background Jobs", "Job cancellation", "Job timeouts and retries", and the `Jobs/` line of the core library list)
- Modify: `CHANGELOG.md` (`## [Unreleased]`)

**Interfaces:**
- Consumes: the behaviour of Tasks 1 to 11; the notes on rows 1 and 7 of the register (C13).
- Produces: nothing.

**Depends on:** Task 3, Task 7, Task 9, Task 10, Task 11

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 1 = 4

- [ ] **Step 1: No new test, because the task changes prose no script reads and its checks are the suites of Steps 3 to 5**

- [ ] **Step 2: Write the documentation**

1. `CHANGELOG.md`, under `## [Unreleased]`: under `### Added`, the public surface of §3.8 (`IJobStorage.RenewClaimAsync`, `RequeueAbandonedJobsAsync`, `TryAdvanceRecurringJobAsync`, `IJobCancellationSignal.Unregister(string, CancellationTokenSource)`, `JobsOptions.ShutdownTimeout`, `JobStorageCorruptedException`, the `FileJobStorage` constructor with a logger); under `### Changed` (create the heading if absent) one line for each behaviour change §3.8 lists, plus: a client cancel of a job that is not running and a delete in any state fail the continuations below it, and a requeue does not bring them back (decision 7); every process sharing a store directory runs this version or later. Add the reflection-JSON line only as row 7's note says the probe found (`claimId` emitted: the line as §3.8 words it; SYSLIB1038 seen: its line too).
2. `CLAUDE.md`: in "Background Jobs" and its two following sections add, in the file's terse style: the claim and heartbeat rule (a worker renews every `AbandonedJobTimeout / 4`; a completion under a lost claim is refused; the EF Core store has neither until the EF Core bridge epic); `ShutdownTimeout` and what happens to a job still running at the timeout; the corrupt-file behaviour (`<file>.bak`, `<file>.corrupted-<hash>`, `JobStorageCorruptedException`, history restarts empty, deleting `jobs.json` by hand needs its backup deleted too); a body that never returns keeps its claim and its worker until the process ends; the rules for a shared directory (the same version, the same `AbandonedJobTimeout`, clocks that agree); continuations of a cancelled or deleted parent end `Failed`. Update the `Jobs/` line of the core library list with `JobStorageCorruptedException` and `ShutdownTimeout`.
3. Read every public member this plan added or changed once more for its XML documentation (§3.9) and fix what is missing.

- [ ] **Step 3: Run the checks on this host**

Run: `tools/warnings.sh core src/Darkraise/Jobs` — expected: no warning.
Run: the Integration check of the header in the background with its timeout — expected: no failed test. A failure outside `Jobs` in an area this plan did not touch is reported in the ledger line, not fixed.

- [ ] **Step 4: Publish and run the NativeAOT host for the Jobs tests**

```bash
export TMPDIR=/var/tmp/jobs-aot && mkdir -p "$TMPDIR" && export AOT_OUT=$(mktemp -d)
systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 1500 dotnet publish tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -r linux-x64 -o "$AOT_OUT" -m:2'; dotnet build-server shutdown
"$AOT_OUT/darkraise-core-tests" --filter Darkraise.Tests.Jobs --not-trait Category=Timing
```

Expected: the publish reports no trim or AOT warning and every Jobs test passes natively. Remove `/var/tmp/jobs-aot` afterwards.

- [ ] **Step 5: Commit, push and read CI on three platforms**

```bash
git add CLAUDE.md CHANGELOG.md
git commit -m "docs(jobs): document the reliability changes"
git branch --show-current   # must match feat/**; otherwise stop and report
ALLOW_PUSH=1 git push -u origin HEAD
tools/ci-wait.sh --event push
tools/ci-dispatch.sh --expect-step "Core tests" --expect-step "Framework tests (JIT)" windows=true macos=true
```

Expected: the push run is green (JIT and NativeAOT framework tests on `ubuntu-24.04`), and the dispatched run's Windows and macOS jobs conclude `success`; read each job's Summary step and confirm the Jobs tests ran and passed on both. A red Jobs test on Windows or macOS is debugged with dforge:systematic-debugging, fixed on the branch with its own commit and pushed the same way; a red step outside this plan's files is reported in the ledger line and in the register (`scripts/register add`), not fixed.

- [ ] **Step 6: Record the outcome**

Add the run URLs and conclusions to the task's ledger line. No merge follows (`Finish: keep`).
