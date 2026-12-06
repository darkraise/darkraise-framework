# Jobs reliability — design

**Written 2026-12-06.** Framework improvement programme, epic M2 #1
(`docs/dforge/registers/2026-12-06-m2-framework-improvement-core-defects.md` row 1; programme spec
`docs/dforge/specs/2026-12-06-framework-improvement-design.md` R64, audit defects D1 to D6 of
`docs/dforge/notes/2026-12-05-framework-audit.md`). darkraise-framework branch `feat/framework-improvement` in
`../darkraise-framework-improvement`, at `6cb4442d1`. Design notes:
`docs/dforge/notes/2026-12-06-jobs-reliability-design-notes.md`. Requirement register:
`docs/dforge/registers/2026-12-06-jobs-reliability.md`.

**Execution strategy:** sequential — inline execution

**Depth:** full — risk

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-12-06).

1. **Process.** Asked: fast mode or the full dforge flow. Answer: **"Full dforge flow (Recommended)"**.
   `Process: architectural, depth full — interface, risk`.
2. **First epic of the programme.** Answer: **"Jobs reliability (Recommended)"**.
3. **D1, an unreadable `jobs.json`, `recurring.json` or history file.** Answer: **"Restore last good copy
   (Recommended)"**. As offered: every write keeps the previous version as a backup; on corruption the corrupt file is
   kept under a unique name and the backup is restored (at most the last change is lost, so one job may run again);
   the store throws only when no readable backup exists.
4. **D2 and D3, where the claim and the heartbeat live.** Answer: **"On the record, hidden from EF (Recommended)"**.
   As offered: `JobRecord` gets internal `ClaimId` and `HeartbeatAt`, persisted by the file store and invisible to
   EF Core; the file store refuses an update whose claim no longer matches; workers renew a heartbeat through one new
   `IJobStorage` method with a default no-op, so the EF store compiles and behaves as today until M14.
5. **Ruled without asking** (design choices made while writing this spec; each is open to the spec review):
   - The temporary file is flushed to disk before it replaces the main file (§3.1). Without it a power loss can tear
     the main file and its backup together, and decision 3 would restore nothing.
   - A restore is reported through an optional logger on `FileJobStorage` (§3.1); the store had none.
   - "Unreadable" means the file does not deserialise (a `JsonException`, a zero-length file included), holds the
     JSON literal `null`, a null element or a record with a null id, or, for the job and recurring files, holds two
     records with one id (§3.1).
   - The sweep's decision moves into the store, as a third default method on `IJobStorage` (§3.2). Decision 4 named
     one new method; a sweep that reads and then updates through `UpdateJobAsync` can re-enqueue a job whose claim
     was renewed in between, which the architecture critic rated High.
   - A write moves the file to its backup name and the temporary file into place, two renames, instead of
     `File.Replace`, whose failure modes differ between Windows and Linux (§3.1).
   - History files keep a backup, as decision 3 says, but are not flushed (§3.1).
   - `IJobCancellationSignal` gets a default method that removes only the caller's own registration (§3.2), because
     this design lets a stale execution and its re-run overlap in one process.
   - The claim rule is stated for every update, not only for `Processing` (§3.2): outside `Processing` both claims
     are null, so nothing else changes.
   - The executor checks the result of every `UpdateJobAsync`, the continuation updates included (§3.3).
   - `JobClient.TriggerRecurringAsync` writes its record through the new conditional advance (§3.4). The audit did
     not list it: its unconditional upsert of a record read earlier can move `NextExecutionAt` back and fire one
     occurrence twice on a single server.
   - `JobsOptions.ShutdownTimeout` accepts `Timeout.InfiniteTimeSpan`, which keeps the old unbounded wait (§3.6).
   - Servers of different versions sharing one directory are not supported (§3.8).
   - A recurring occurrence is fired at most once: a crash between the advance and the job's creation loses that one
     occurrence (§3.4). This is today's order, kept.
   - A job still running when `StopAsync` times out is left `Processing` for the sweep and no longer renewed
     (§3.6), so a body that ignores cancellation can overlap its re-run in a process that stays alive. Renewing
     after the stop would write to a store the host may already have disposed.
   - CI runs once, at the epic's end: one push, with the Windows and macOS dispatch (§5). `CLAUDE.md` records the
     owner's rule of 2026-11-29, "CI runs once per epic, pushed at its end", so no early run was offered.
6. **A6, an unreadable history file with no readable backup.** Asked at the spec review: restart that job's history
   empty, or throw as the store does for `jobs.json`. Answer: **"Restart empty (Recommended)"**. As offered: the
   corrupt copy is kept, one warning is logged, the history restarts empty and the job still runs (§3.1).
7. **A29, continuations of a parent the client cancels or deletes.** Asked at the spec review: (1) both fail the
   chain, (2) only a job deleted while it ran, (3) leave it out. Answer: **"1: Both fail the chain (Recommended)"**.
   As offered: `CancelAsync` on a job that is not running, and `DeleteAsync` in any state, fail every continuation
   below it; requeueing a cancelled or deleted parent no longer brings its continuations back (§3.5).
8. **Spec review.** Answer: **"Approve and run unattended"**.

Early CI: none

Finish: keep

Worktree: in-place

## 1. Problem

The audit confirmed six defects in `src/Darkraise/Jobs`. No commit has touched the folder since the audit's
`a9f07b16d`; all six were re-read on this branch and hold. Line numbers are this branch's.

- **D1, the queue is lost.** `FileJobStorage.ReadJobsAsync` (`Storage/FileJobStorage.cs:333-356`) returns an empty
  dictionary on a `JsonException`, and the next write persists it. The copy it keeps has the fixed name
  `jobs.json.corrupted` and is overwritten each time. `ReadRecurringAsync` (366-389) and `ReadHistoryAsync` (408-431)
  do the same, which the audit did not list. Writes already go through a temporary file and a rename.
- **D2, a running job is re-enqueued.** `MaintenanceTask.SweepAbandonedJobsAsync` (`Server/MaintenanceTask.cs:108-144`)
  decides from `StartedAt` alone, so a job that runs longer than `AbandonedJobTimeout` is handed to a second worker
  while the first still runs it.
- **D3, a stale worker completes a job it no longer owns.** `FileJobStorage.UpdateJobAsync` (57-67) compares only the
  state. `JobExecutor.MarkSucceeded` (`Server/JobExecutor.cs:192-215`) discards the update's result, then writes
  history and starts continuations. `MarkCancelled`, `MarkFailed`, `MarkUnregistered`, the shutdown re-enqueue
  (133-154), `TriggerContinuationsAsync` and `FailContinuationsAsync` discard it too, which the audit did not list.
  The same hole lets a job the client deleted while it ran write a completion and start continuations.
- **D4, a recurring job fires twice.** `RecurringJobScheduler.EnqueueRecurringJobAsync`
  (`Server/RecurringJobScheduler.cs:85-152`) upserts the advanced record unconditionally, then creates the job; two
  servers that both read the due record both fire it. `JobClient.TriggerRecurringAsync` (`Client/JobClient.cs:279-320`)
  upserts a record it read earlier, so it can undo a scheduler's advance.
- **D5, deep continuations wait for ever.** `JobExecutor.FailContinuationsAsync` (369-397) fails the direct
  continuations only; a continuation of a continuation stays `AwaitingParent`.
- **D6, shutdown can hang.** `JobServer.StopAsync` (`Server/JobServer.cs:164-205`) cancels, then awaits every worker
  with no limit; a job that ignores cancellation blocks it, and `Dispose` with it.

## 2. Scope

In scope: the six defects in the core Jobs module and the file store, their regression tests, and the documentation
of the behaviour that changes.

Out of scope:

- **`src/Darkraise.Jobs.EFCore` does not change.** It belongs to the data programme until M14 (programme spec §5).
  `JobsDbContext` maps `JobRecord` by convention and `EfCoreJobStorage` creates its tables with `EnsureCreated`, so a
  new public property on `JobRecord` would become a column that existing job databases lack. `JobRecord` therefore
  gets no new public member. The EF store keeps D2, D3 and D4 until M14's epic "EF Core bridge and job store" (R97);
  the register carries the deferred row. "Behaves as today" is about the store: the executor's checked results
  (§3.3), the continuation walk (§3.5) and `ShutdownTimeout` (§3.6) apply whichever store is used.
- The file store reading and rewriting every job per operation (P34) is R83. D7 is R97.
- Cancellation across servers stays process-local, as `CLAUDE.md` says. The heartbeat is not used to carry it.
- No new option for the heartbeat interval, and no public clock option.

## 3. Design

### 3.1 Durable JSON files (D1)

One internal helper in `Jobs/Storage` reads and writes the three kinds of file (`jobs.json`, `recurring.json`,
`history/<id>.json`). `FileJobStorage` keeps its lock: every call below runs under `StorageLock`, which excludes other
threads and other processes.

**Write.** Serialise to `<file>.tmp` and flush it to disk; when the file exists, move it to `<file>.bak`
(`File.Move`, overwriting the old backup); then move the temporary file into place. Every write in `FileJobStorage`
follows a successful read of the same file under the same lock, so the backup always holds content that parsed. The
one intermediate state, on every operating system, is "file missing, backup present", which read case 3 handles; a
failure of the second move leaves that state, the caller gets the I/O error and the next read restores the backup.
`File.Replace` is not used: on Windows it can fail on metadata errors and leaves other intermediate states, and on
Linux it never produces the state case 3 was written for. Failed moves are not retried, as today.

The flush applies to `jobs.json` and `recurring.json`. It adds one flush to every fetch, update, renewal and
recurring advance; the file store already rewrites the whole file on each (P34, R83), and the plan records the run
time of the Jobs tests before and after the flush in the register, measured with `TMPDIR` on a real disk: the tests
write under the temporary folder, and a flush costs nothing on a tmpfs. History files are not flushed. The flush has no
acceptance statement, because no test can cut the power; the final review reads the write path for it.

**Read.**

1. The file deserialises: return it.
2. The file and its backup are both missing: empty.
3. The file is missing and the backup deserialises (a write was interrupted, or a person deleted the file but not
   its backup): restore the backup and return it.
4. The file is unreadable: keep a copy as `<file>.corrupted-<first 16 hex digits of the SHA-256 of its bytes>`,
   skipped when that name exists, so each distinct corruption is kept once and a polling server cannot flood the
   folder. If the copy cannot be written, that I/O error propagates and nothing else changes. Then, when the backup
   deserialises, restore it and return it. Otherwise keep a copy of the unreadable backup the same way and throw
   `JobStorageCorruptedException`, leaving the file where it is, so every later operation throws until a person
   repairs or deletes it.
5. The file is missing and the backup is unreadable: keep a copy of the backup the same way and throw
   `JobStorageCorruptedException` naming the backup.

"Missing" means that opening the file fails with file-not-found. `File.Exists`, which today's code uses, is also
false on an access error and would turn case 3 into a restore over a good file.

A restore copies the backup to the temporary file, flushes it and moves it over the file with
`File.Move(tmp, file, overwrite: true)`. It never goes through the write above, which would turn the corrupt file
into the backup; after a restore the backup still holds what it held.

"Unreadable" is a `JsonException` (a zero-length file is one), the JSON literal `null`, a null element or a record
with a null id, none of which the store writes, or, for `jobs.json` and `recurring.json`, two records with one id. An I/O error on the read
(a locked file, no permission) is not corruption and propagates as today. A file with or without a byte order mark
loads.

`JobStorageCorruptedException` is a new public sealed exception in `Darkraise.Jobs.Storage` with `FilePath` and
`PreservedCopyPath` (the kept copy of the file, or of the backup in case 5). Its message says that the file and its
backup must both be repaired or deleted: deleting the file alone leads to case 5. The server's loops already catch, log and retry any exception, so a store with
no readable backup logs an error on every poll and runs nothing until it is repaired; no backoff is added.

**Reporting a restore.** `FileJobStorage` gets a second public constructor,
`FileJobStorage(FileStorageOptions? options, ISimpleLogger? logger)`. A restore writes one warning naming the file
and the backup: in case 4 it also names the kept copy and says that the last change to the file is lost; in case 3
it says that a write was interrupted or the file was removed, and nothing acknowledged is lost.
`JobsRegistration.AddJobs` and `JobsBuilder.ConfigureFileStorage` pass the logger
`Jobs.Storage` when a logger factory is registered.

**History files** go through the same routine with one difference (decision 6, A6): with no readable
backup (cases 4 and 5) the corrupt copies are kept, the file and an unreadable backup are removed, one warning is
logged and the history restarts empty, instead of throwing. History is a log, and the worker writes a history entry
between fetching a job and executing it: a throw there would skip the execution every time the job is fetched, so a
damaged log would keep an intact job from ever running. History files are not flushed, so after a power loss a
history file and its backup can both be torn: for history this case is the ordinary one, not a rare one. Purging a job deletes its history file,
that file's backup and its temporary file. Kept corrupt copies are never deleted by the store.

After a restore the store is one write behind: the last change is lost. A job fetched in that write is `Enqueued`
again and runs again; a job completed in that write is `Processing` again and is recovered by the sweep; a job
created in that write is gone although its caller holds its id, and its history file stays behind, which the purge
never removes because it follows the job list; a job deleted or cancelled in that write is back in its earlier
state. Deleting `jobs.json` by hand no longer empties the queue: its backup must be deleted with it.

### 3.2 Claims and heartbeat (D2, D3)

`JobRecord` gets two internal properties, both `[JsonInclude]` so the source-generated `JobStorageJsonContext`
persists them as `claimId` and `heartbeatAt`:

- `ClaimId` (`string?`): a new random id for each fetch.
- `HeartbeatAt` (`DateTime?`, UTC): when the claim was last renewed.

**`FileJobStorage`.**

- `FetchNextJobAsync` sets `ClaimId` to a new id, and `HeartbeatAt` and `StartedAt` to the fetch time read from the
  time seam (§3.7), beside `State` and `ServerName`.
- `UpdateJobAsync` applies the update only when the persisted record has the expected state **and** the same
  `ClaimId` as the caller's record. When the state it writes is not `Processing` it clears `ClaimId` and
  `HeartbeatAt`. When the job stays `Processing` it keeps the later of the two `HeartbeatAt` values, so a
  whole-record write from a copy read before a renewal cannot move the heartbeat back.
- New `RenewClaimAsync` (below) sets `HeartbeatAt` on the persisted record, and on the caller's copy, and writes
  nothing else. A whole-record write from the worker's copy would erase a `CancellationRequestedAt` that
  `CancelAsync` set meanwhile.
- New `RequeueAbandonedJobsAsync` (below) decides and re-enqueues under one lock.

`JobClient.CancelAsync` and `JobClient.DeleteAsync` read the record fresh, so their updates carry the current claim
and pass as today. A caller holding a copy read before the job was re-claimed is refused, which is the point.

**`IJobStorage`** gets two default interface methods here (§3.4 adds a third):

```csharp
Task<bool> RenewClaimAsync(JobRecord job, DateTime now, CancellationToken cancellationToken = default)
    => Task.FromResult(true);

Task<IReadOnlyList<JobRecord>> RequeueAbandonedJobsAsync(
    DateTime abandonedBefore, CancellationToken cancellationToken = default);   // default body: today's sweep loop
```

`RenewClaimAsync` returns false when the job is no longer `Processing` under the caller's claim.
`RequeueAbandonedJobsAsync` re-enqueues every `Processing` job whose `HeartbeatAt ?? StartedAt` is at or before
`abandonedBefore`, clearing `StartedAt`, `ServerName` and `CancellationRequestedAt` as the sweep does today, and
`ClaimId` and `HeartbeatAt` with them, and returns the jobs it re-enqueued. Its default body is the loop `SweepAbandonedJobsAsync` runs today: read the
`Processing` jobs, update each guarded by its state. The file store overrides all three methods. A store that
decorates another must forward them, or it silently falls back to the defaults; the XML documentation of each method
says what a decorator that does not forward loses, and that a store outside the `Darkraise` assembly cannot honour
the claim before M14, because `ClaimId` and `HeartbeatAt` are internal.

**Executor.** While a job's body runs, the executor renews the claim every `AbandonedJobTimeout / 4` (no renewal when
the timeout is zero or negative). A renewal that returns false means another party owns the job: the executor logs a
warning, cancels the job's token and, when the body ends, writes nothing to the job, its history or its
continuations, whatever the body did. The worker waits for the body as it does today, so a body that ignores
cancellation keeps its worker until it returns. A renewal that throws is logged and tried again at the next
interval. Renewal runs until the execution ends, or until `StopAsync` gives the job up at `ShutdownTimeout` (§3.6).
The shutdown token alone does not stop it: with a long or unlimited `ShutdownTimeout`, another server sharing the
store would otherwise sweep a job whose own server is still waiting for it. Before the executor writes an outcome it
stops the renewal loop and waits for a renewal in flight; a false result that arrives after that is ignored, so a
renewal that loses the lock to the job's own completion does not log a lost claim.

When a renewal or a completion is refused because the persisted record is `Processing` with no claim at all, the
warning adds the likely cause: a server older than this change wrote the directory (§3.8).

**Sweep.** `SweepAbandonedJobsAsync` calls `RequeueAbandonedJobsAsync(now - AbandonedJobTimeout)` and writes the
history entry and the log line for each job it returns, each on its own: a failed history write is logged and the
rest still get theirs, since every returned job is already re-enqueued. In the file store the decision and the write happen under
one lock, as `FetchAndEnqueueDueScheduledJobsAsync` already does for scheduled jobs: a renewal lands either before
the decision, and keeps the job, or after the re-enqueue, and returns false. A record with no heartbeat (a store
without claims, or a file written before this change) is swept by `StartedAt` as today. Three renewals must be
missed before a live worker's job is swept; that worker's next renewal then returns false and its job is cancelled.
The renewal interval comes from the worker's `AbandonedJobTimeout` and the threshold from the sweeper's, so every
server sharing a store uses the same value and clocks that agree to well within it.

**Cancellation signal.** A stale execution and the re-run of the same job can now be alive in one process (after a
lost claim, or after a timed-out stop and a restart). `JobCancellationSignal` keys its registrations by job id, and
the stale execution's `Unregister` would remove the re-run's registration, after which `CancelAsync` could not reach
the re-run. `IJobCancellationSignal` gets a default interface method,
`void Unregister(string jobId, CancellationTokenSource cancellationTokenSource) => Unregister(jobId);`, which
`JobCancellationSignal` overrides to remove the entry only when it still holds that source. The executor calls it.

### 3.3 Checked transitions in the executor (D3)

Every `UpdateJobAsync` result in `JobExecutor` is checked: `MarkSucceeded`, `MarkCancelled`, `MarkFailed`,
`MarkUnregistered`, the shutdown re-enqueue, and the per-continuation updates of `TriggerContinuationsAsync` and
`FailContinuationsAsync`. On false the executor logs a warning naming the job and the state it tried to write, writes
no history entry and touches no continuation of that job.

With the EF store the result is false only when the state changed, which already stops a completion of a job that
was swept and not yet fetched again; the fetched-again case stays open there until M14.

### 3.4 Recurring jobs (D4)

`IJobStorage` gets a second default interface method:

```csharp
async Task<bool> TryAdvanceRecurringJobAsync(
    RecurringJobRecord recurringJob, DateTime? expectedNextExecutionAt, CancellationToken cancellationToken = default)
{
    await UpsertRecurringJobAsync(recurringJob, cancellationToken);
    return true;
}
```

The file store overrides it: under its lock it returns false when the recurring job no longer exists or its persisted
`NextExecutionAt` differs from `expectedNextExecutionAt`, and otherwise stores the record and returns true.

`RecurringJobScheduler` passes the `NextExecutionAt` it read and creates the job only on true; on false it does
nothing, because another server fired the occurrence or the client removed the recurring job. A removed recurring job
is therefore no longer recreated by a scheduler that read it just before.

`JobClient.TriggerRecurringAsync` creates its job as today, then records `LastJobId` and `LastExecutedAt` through the
same method with the `NextExecutionAt` it read; on false it reads the record again and repeats, and stops when the
recurring job is gone. It never writes an older `NextExecutionAt` over a newer one, and when the record it reads
again carries a later `LastExecutedAt` than its own, it leaves `LastExecutedAt` and `LastJobId` as they are.

The order stays "advance, then create". A crash between the two loses that one occurrence; the next one fires
normally. Firing at most once is preferred to firing twice.

### 3.5 Continuations (D5)

One internal routine fails the whole chain below a parent that failed permanently, was cancelled or was unregistered.
It walks iteratively: for each parent it takes the `AwaitingParent` continuations, fails each, checks the update's
result, writes the history entry and descends only when the update was applied. The reason names the direct parent,
as today. A continuation that left `AwaitingParent` before the walk reached it is not touched.

The client's paths (decision 7, A29): the client's `CancelAsync` and `DeleteAsync` of a job that is not running fail no
continuation today, so its continuations wait for a parent that is terminal, and a deleted parent is purged within
`MaintenanceInterval`. The executor already fails continuations of a job cancelled while it ran. This epic also
opens a third path: today a job deleted while it runs still starts its continuations when its body ends, through
the unchecked completion; with §3.3 that completion is refused, nothing starts or fails them, and
`AwaitingParent` jobs are never purged. This spec has the client call the same routine: `CancelAsync` for a job that
is not running, `DeleteAsync` for a job in any state. The cost: `RequeueAsync` accepts a cancelled or deleted job, and today its
continuations still wait and run when the requeued parent succeeds; with this change they are already `Failed` and a
requeue does not bring them back, as is already the case for a parent that failed or was cancelled while running.
The architecture critic advised leaving this path out of the epic, since it is none of D1 to D6; the owner kept it
at the spec review (decision 7).

### 3.6 Shutdown (D6)

`JobsOptions.ShutdownTimeout`, default 30 seconds. Zero does not wait; `Timeout.InfiniteTimeSpan` waits without
limit, as before this change; any other negative value, and a value above the longest timer period (4,294,967,294
milliseconds, about 49.7 days), throws `ArgumentOutOfRangeException` from the setter, not later inside `StopAsync`.

`StopAsync` cancels as today, then waits for the workers and the background loops together for at most
`ShutdownTimeout`. When the time is up it logs one warning for each job still running, resets the server and
returns. `DisposeAsync` and `Dispose` go through `StopAsync` and are bounded with it. The cancellation source is
disposed only when everything ended; an abandoned worker still holds its token.

A job abandoned this way stays `Processing` in the store. Its renewal ran while `StopAsync` waited and stops when
`StopAsync` gives it up, so the sweep of any server re-enqueues it once its heartbeat is older than `AbandonedJobTimeout`. If its body ends before that, its
completion is written under its still valid claim (a cancelled body is re-enqueued, a returned one succeeds). If its
body ends after the job was fetched again, the claim refuses it. A body that ignores cancellation and keeps running
in a process that stays alive can therefore overlap its own re-run; before this change it blocked shutdown for ever.
`StartAsync` after a timed-out stop starts a new set of workers; until the abandoned bodies return, more bodies than
`WorkerCount` can be running.

### 3.7 Time seam

Every timestamp and wait this epic adds or compares (the claim's times, the renewal interval, the sweep's
comparison, the stop timeout) reads a `TimeProvider` passed through internal constructors of `FileJobStorage`,
`JobServer`, `JobExecutor` and `MaintenanceTask`; public constructors pass `TimeProvider.System`. Tests use
`tests/Darkraise.Core.Tests/ManualClock.cs`, the suite's one manual clock (`ManualClockGuardTests`).
`RecurringJobScheduler` gets an internal method that runs one pass for a given `now`, which its loop calls, as
`SweepAbandonedJobsAsync(now)` already is for the sweep. The loops' own polling waits and the module's other
`DateTime.UtcNow` reads are not converted; no test of this epic runs those loops against time.

### 3.8 Public surface and compatibility

Added: `IJobStorage.RenewClaimAsync`, `IJobStorage.RequeueAbandonedJobsAsync`,
`IJobStorage.TryAdvanceRecurringJobAsync` and `IJobCancellationSignal.Unregister(string, CancellationTokenSource)`
(all default interface methods), `JobsOptions.ShutdownTimeout`, `JobStorageCorruptedException`, and the
`FileJobStorage` constructor with a logger.
`JobRecord`'s public properties stay the twenty of today; a reflection guard in `tests/Darkraise.Tests` pins the
list.

Behaviour that changes, each a `CHANGELOG.md` line:

- An unreadable store file is restored from its backup or throws; it is never read as empty. `<file>.bak` files
  appear beside the store's files, and a kept corrupt copy is named `<file>.corrupted-<hash>`.
- `StopAsync` returns after `ShutdownTimeout` (30 seconds) even when a job has not ended. Such a job stays
  `Processing` and runs again only after `AbandonedJobTimeout`.
- A job that runs longer than `AbandonedJobTimeout` on a live server is no longer run a second time, and a
  completion from a worker that lost its claim is refused.
- The cost of that: a job whose body ignores the cancellation of its timeout keeps its claim renewed while its
  process lives, so it stays `Processing` and holds a worker until the process ends. Before this change the sweep
  ran it again after `AbandonedJobTimeout`.
- A recurring job removed while a scheduler was firing it stays removed.
- `DeleteAsync` on a running job now stops it: the worker's next renewal finds the claim gone and cancels the body,
  on whichever server it runs. `CancelAsync` stays process-local.
- Deleting `jobs.json` by hand no longer empties the queue while `jobs.json.bak` exists.
- Code that serialises a `JobRecord` with reflection-based `System.Text.Json` (a dashboard endpoint, for example)
  now also emits `claimId` and `heartbeatAt`, because that serializer honours `[JsonInclude]` on internal
  properties. This is an inference from the .NET documentation; the plan's first task checks it, and also compiles
  a source-generated `JsonSerializerContext` that lists `JobRecord` from a second assembly: if that reports
  SYSLIB1038 for the two properties, this list gains the line.

Files written before this change load: the two new properties are absent and read as null. A build before this
change ignores the two properties when it reads and drops them when it writes, and the file store rewrites every job
on each write, so an older server sharing a directory would erase every claim: the new server's running jobs are
then cancelled at their next renewal, their completions are refused and they run again after the sweep. **Every
process sharing a store directory runs this version or later**, and an older process is stopped before a newer one
starts on the same directory (a restart that overlaps the old process's shutdown is the ordinary way to get this
wrong); the documentation says so, and the warning of §3.2 names the cause when it happens.

### 3.9 Documentation

`CLAUDE.md`'s job sections gain the claim and heartbeat rule, `ShutdownTimeout`, the corrupt-file behaviour, what
happens to a body that never returns, and the rules for a shared directory (the same version, the same
`AbandonedJobTimeout`, clocks that agree); `CHANGELOG.md` gets the entries of §3.8; the XML documentation of the
changed members says what changed.

## 4. Testing

- The tests live with the module's, in `tests/Darkraise.Core.Tests/Jobs` on `Darkraise.Testing`, so each runs under
  the JIT and in the NativeAOT host (`core-tests-aot`); the claim's persistence (A20) is thereby checked through the
  source-generated JSON context on both. The reflection guard (A35) lives in `tests/Darkraise.Tests`, where the
  reflection guards are.
- Each of D1 to D6 has at least one regression test that is run and seen to fail on the code before its fix
  (programme spec §5).
- Time is driven by `ManualClock`. No test added here waits on the wall clock for a result, and none carries
  `Category=Timing`.
- Two servers over one store are two `FileJobStorage` instances over one directory in one process: each has its own
  semaphore and they exclude each other through the lock file, as two processes do.
- Interleavings (A24, A25, A28) use a wrapping `IJobStorage` that runs a callback between two calls, as
  `JobShutdownWriteTests` already does. Every wrapper, the two existing ones (`CancelAfterFetchStorage`,
  `ProbeStorage`) included, forwards the three new methods; only A26's store leaves them at their defaults, on
  purpose.
- No test runs the server's polling loops against time. A14 drives `JobExecutor` directly and calls
  `SweepAbandonedJobsAsync(now)` between clock advances, waiting on a signal the wrapping store completes when
  `RenewClaimAsync` has returned, because `ManualClock.Advance` fires the renewal timer but does not wait for its
  write. A23 and A25 call the scheduler's single pass (§3.7). A30 to A33 start a real `JobServer` with the manual
  clock and release its jobs through signals.

## 5. CI

A push to `feat/**` runs the core suite on `ubuntu-24.04` under the JIT and NativeAOT. Windows and macOS run only
from `ci.yml`'s dispatch inputs `windows` and `macos`; this host covers neither. Moving a file over one that
another handle holds open fails on Windows where it succeeds on Linux, so the plan's last task pushes the branch and dispatches `ci.yml` with `windows=true`
and `macos=true`, and reads the Jobs tests in both. The epic does not merge (`Finish: keep`); the merge gates of
`docs/dforge/gates.md` run when the programme branch merges.

## Acceptance

Durable files (D1):

A1. [test, neg, high] With an unreadable `jobs.json` and a readable `jobs.json.bak`, the next operation returns the backup's jobs and not an empty queue, `jobs.json` holds them again, and a `jobs.json.corrupted-<16 hex digits>` file holds the corrupt bytes; `jobs.json.bak` still holds the backup's content.
A2. [test, neg, high] With an unreadable `jobs.json` and no readable backup, every job operation throws `JobStorageCorruptedException` whose `FilePath` and `PreservedCopyPath` name the file and the kept copy; after three operations `jobs.json` is byte for byte unchanged and exactly one kept copy exists.
A3. [test, high] Two different corruptions of `jobs.json` leave two kept copies, each holding its own bytes.
A4. [test, high] With `jobs.json` missing and `jobs.json.bak` readable, the next operation returns the backup's jobs and `jobs.json` exists again.
A5. [test, neg, high] The behaviour of A1 and A2 holds for `recurring.json` and its backup.
A6. [test, confirmed] An unreadable history file with no readable backup is kept under its `corrupted-<hash>` name, the job's history restarts empty and the operation does not throw.
A7. [test, high] An unreadable history file with a readable backup is restored from the backup, its corrupt bytes are kept and its backup still holds the backup's content, as A1.
A8. [test, neg, high] A zero-length `jobs.json`, one holding only the JSON literal `null`, one with a null element, one with a record whose id is null and one with two records of one id are each unreadable in the sense of A1 and A2: none is read as an empty queue.
A9. [test, high] After a write that replaced an existing store file, `<file>.bak` holds the content the file had before that write.
A10. [test, high] A restore from an unreadable file writes one warning to the store's logger naming the file and the kept copy and saying that the last change is lost; a restore of a missing file writes one warning that names the file and does not say so.
A11. [test, high] Purging a job deletes its history file and that file's backup.

Claims and heartbeat (D2, D3):

A12. [test, neg, high] A `Processing` job whose claim was renewed within `AbandonedJobTimeout` is not re-enqueued by the sweep, however long ago it started.
A13. [test, high] A `Processing` job whose last heartbeat, or start when it has no heartbeat, is older than `AbandonedJobTimeout` is re-enqueued by the sweep, and its stored record has no claim and no heartbeat.
A14. [test, neg, high] A job whose body runs for three times `AbandonedJobTimeout` while its executor is alive, with the sweep run at every sweep interval, executes exactly once and ends `Succeeded`.
A15. [test, high] When a renewal reports the claim lost, the job's cancellation token is cancelled and that execution writes no state, no history entry and no continuation change.
A16. [test, neg, high] After the sweep re-enqueued a job and a second worker fetched it, the first worker's success leaves the job `Processing` under the second claim, writes no history entry and enqueues no continuation.
A17. [test, neg, high] In the situation of A16, the first worker's failure or cancellation leaves the retry count unchanged, writes no history entry and fails no continuation.
A18. [test, neg, high] A job the client deleted while it ran stays `Deleted` when its body ends: no completion state, no completion history entry and no continuation enqueued, and its continuations end `Failed`.
A19. [test, high] `CancelAsync` on a `Processing` job still records the request and cancels the job, which ends `Cancelled` with its history entry.
A20. [test, high] A new `FileJobStorage` over the same directory refuses an update that carries a stale claim.
A21. [test, high] A `jobs.json` written before this change (byte order mark, no claim properties) loads, and its `Processing` job is swept by `StartedAt`.
A22. [test, neg, high] When the store refuses the shutdown re-enqueue of a job, no "Re-enqueued due to server shutdown" history entry is written.

Recurring jobs (D4):

A23. [test, neg, high] Two schedulers over one file store and one due occurrence create exactly one job.
A24. [test, neg, high] A recurring job removed between a scheduler's read and its advance is not recreated and creates no job.
A25. [test, neg, high] A `TriggerRecurringAsync` that read the record before a scheduler advanced it leaves `NextExecutionAt` at the advanced value, so the scheduler creates no second job for that occurrence.
A26. [test, high] With a store that overrides none of the three new `IJobStorage` methods, recurring jobs still fire, jobs complete, and a `Processing` job is swept by `StartedAt`.

Continuations (D5):

A27. [test, high] In a chain of a parent, a continuation and a continuation of that continuation, when the parent fails permanently, is cancelled or is unregistered, both continuations end `Failed` with a history entry each and none stays `AwaitingParent`.
A28. [test, neg, high] When a parent succeeds, a continuation the client cancelled meanwhile stays `Cancelled` and gets no "enqueued" history entry.
A29. [test, confirmed] `CancelAsync` on a job that is not running, and `DeleteAsync` on a job in any state, a running one included, fail every continuation below it, as A27.

Shutdown (D6):

A30. [test, high] With a job that ignores cancellation, `StopAsync` returns once `ShutdownTimeout` has passed on the test clock; the job stays `Processing`, a warning names it and `IsRunning` is false.
A31. [test, high] With jobs that observe cancellation, `StopAsync` re-enqueues them and returns when they end, without the clock reaching `ShutdownTimeout`.
A32. [test, high] A job left `Processing` by a timed-out stop is re-enqueued by the sweep once its heartbeat is older than `AbandonedJobTimeout`, and the abandoned body's later return changes nothing in the store.
A33. [test, high] `StartAsync` after a timed-out stop runs newly enqueued jobs.
A34. [test, neg, high] `JobsOptions.ShutdownTimeout` defaults to 30 seconds, accepts zero and `Timeout.InfiniteTimeSpan`, and throws `ArgumentOutOfRangeException` for any other negative value and for a value above 4,294,967,294 milliseconds.

Surface:

A35. [test, neg, high] The public properties of `JobRecord` are exactly the twenty of today.

Added after the architecture critic:

A36. [test, neg, high] With the file store, a renewal and a sweep racing over a job whose heartbeat is older than `AbandonedJobTimeout` end in one of two states, over many concurrent repetitions: the job is `Enqueued` and the renewal returned false, or the job is `Processing` with the new heartbeat; never `Enqueued` after a renewal that returned true.
A37. [test, high] After an execution lost its claim and the same job runs again in the same process, `CancelAsync` cancels the re-run, also after the stale execution has ended.
A38. [test, high] When a renewal finds its job `Processing` with no claim at all, the warning names an older server writing the directory as the likely cause.

Added after the Fable review:

A39. [test, neg, high] While `StopAsync` is still waiting for a running job, the job's claim is renewed and a sweep does not re-enqueue it.
A40. [test, high] With an unreadable `jobs.json` and an unreadable `jobs.json.bak`, a kept copy of each exists, and the exception's message says that both must be repaired or deleted.

## Riskiest assumption

That `ClaimId` and `HeartbeatAt` can be persisted by the file store while staying invisible to EF Core: decision 4
rests on it, and if EF Core mapped them, existing job databases would lack two columns.

- The JSON half: a scratch console app (`net10.0`, `PublishAot`, warnings as errors) round-tripped a class with
  `[JsonInclude] internal string? ClaimId` and `[JsonInclude] internal DateTime? HeartbeatAt` through a
  source-generated `JsonSerializerContext`, the `DateTime` to the tick, and `GetProperties()` listed only the public
  property (2026-12-06, design notes §Probe).
- The EF Core half: a scratch console app on `Microsoft.EntityFrameworkCore.Sqlite` 10.0.3 (the version
  `Darkraise.Jobs.EFCore` references), with an entity shaped like `JobRecord` plus the two internal properties and
  the same `ToTable`, `HasKey` and `IsConcurrencyToken` calls, run with `dotnet run -c Release` on 2026-12-06,
  printed `mapped: Id, StartedAt, State` and a `CREATE TABLE` without either column. The convention is documented at
  https://learn.microsoft.com/ef/core/modeling/entity-properties.

Both probes used a stand-in class. The plan's first task repeats the EF Core half against the real `JobsDbContext`
model once `JobRecord` has the two properties, with a scratch probe that is not committed, before anything is built
on them. The same task checks the two effects of §3.8 on code outside the module: what reflection-based JSON emits
for a `JobRecord`, and whether a source-generated context in a second assembly that lists `JobRecord` reports
SYSLIB1038.

## Critic findings

Architecture critic, 2026-12-06 (`.dforge/critic-2026-12-06-jobs-reliability-design-report.md`): 0 Blocker, 1 High,
9 Medium, 7 Nit.

- **High, fixed.** The sweep decided on a snapshot, so a renewal between its read and its update was overwritten and
  a live job re-enqueued. The decision now happens in the store under one lock (`RequeueAbandonedJobsAsync`, §3.2,
  A36).
- Medium, fixed. A decorating store that does not forward the new methods falls back to the defaults without a
  sign: every test wrapper forwards them and the methods' documentation says what is lost (§3.2, §4). No guard test
  and no start-up detection were added.
- Medium, fixed. A14, A23 and A25 could not be tested without wall-clock waits: §4 names the harness and §3.7 adds
  the scheduler's single pass.
- Medium, fixed. A stale execution's `Unregister` removed the re-run's cancellation registration: §3.2
  (Cancellation signal), A37; §3.2 and §3.6 now say that the worker waits for an abandoned body.
- Medium, fixed in part. Mixed versions on one directory: the refusal warning names the cause (§3.2, A38) and §3.8
  describes the restart overlap. No format marker was added.
- Medium, fixed. `File.Replace` differs between Windows and Linux: the write is two renames with one intermediate
  state (§3.1).
- Medium, fixed. The restore named no write primitive and could have turned the corrupt file into the backup: §3.1,
  A1 and A7.
- Medium, kept. History files keep their backup, because the owner's decision 3 names them; they are not flushed,
  and §3.1 states the flush's cost for the other two files.
- Medium, answered by the owner. A29 is none of D1 to D6 and changes what a requeue does; the owner kept it at the
  spec review (decision 7, §3.5).
- Medium, fixed. Caller-visible effects missing from §3.8 and §3.1 (a delete now stops a running job, a hand-deleted
  `jobs.json` comes back, what a restore can lose, the orphan history file): added.
- Nit, not changed. A store with no readable backup logs an error on every poll of every loop.
- Nit, fixed. A null element and duplicate ids are unreadable too (§3.1, A8).
- Nit, fixed. `StartedAt` and `HeartbeatAt` come from the same clock (§3.2).
- Nit, not changed. After a renewal throws, the next attempt waits a whole interval.
- Nit, fixed. R64 reads "D1 to D6 are fixed" while the EF store keeps D2 to D4: the M2 register row's note cites the
  deferred row of this epic's register.
- Nit, fixed. `TriggerRecurringAsync` no longer moves `LastExecutedAt` back (§3.4).
- Nit, recorded. Reflection-based JSON serialisation of a `JobRecord` emits the two new properties (§3.8); the plan's
  first task checks it.

## Review rulings

Fable, round 1 of the spec review, 2026-12-06 (`.dforge/spec-review-2026-12-06-jobs-reliability-design-1-report.md`):
47 rulings, 2 items left to the owner (A6, A29), no Blocker or High open, so no second round.

- Decisions 1 to 4 — kept by the spec; read case 3 is beyond the owner's answer and stands because the two-rename write needs it.
- Decision 4 — §2 now says that the checked results, the continuation walk and `ShutdownTimeout` apply with the EF store too.
- Decision 5, every choice — kept: the flush, the logger constructor, the claim rule on every update, the checked results, `TriggerRecurringAsync` through the conditional advance, the infinite `ShutdownTimeout`, no mixed versions and no format marker, at most one firing per occurrence, the sweep in the store, two renames, the unflushed history backup, the two-argument `Unregister`.
- "Unreadable" — a record whose id is null is unreadable too (§3.1, A8).
- `RequeueAbandonedJobsAsync` — its description says that it clears `ClaimId` and `HeartbeatAt` (§3.2).
- History files — §3.1 says that a torn file and backup is the ordinary case after a power loss.
- `ShutdownTimeout` — the setter rejects a value above the longest timer period (§3.6, A34).
- Critic High, the sweep on a snapshot — fixed by the design as written; nothing further.
- Critic findings left unchanged (an error on every poll, a failed renewal waits one interval, the history backup) — sound.
- New store methods — their documentation says that a store outside the `Darkraise` assembly cannot honour the claim before M14 (§3.2).
- A14 — "on a live server" became "while its executor is alive".
- Reflection-based JSON — the plan's first task also compiles a source-generated context in a second assembly and looks for SYSLIB1038 (§3.8, Riskiest assumption).
- Medium, renewal stopped when the shutdown token fired — renewal now runs until the execution ends or `StopAsync` gives the job up (§3.2, §3.6, A39).
- Medium, continuations of a job deleted while it ran — their outcome follows the owner's answer to A29; §3.5 and A29 state the recommended one.
- Medium, a body that never returns — §3.8 and the documentation state that it holds its claim and its worker until the process ends.
- Medium, the flush's measured cost — measured with `TMPDIR` on a real disk (§3.1).
- Nit — servers sharing a store use the same `AbandonedJobTimeout` and agreeing clocks (§3.2, §3.9).
- Nit — "missing" means file-not-found on open, not `File.Exists` (§3.1).
- Nit — an unreadable backup is kept under its own `corrupted-<hash>` name, and the exception says that both files must be repaired or deleted (§3.1, A40).
- Nit — the executor stops the renewal loop and awaits a renewal in flight before it writes an outcome (§3.2).
- Nit — the sweep writes each returned job's history entry on its own (§3.2).
- Nit — the two restore warnings differ: only the one after corruption says that the last change is lost (§3.1, A10).
- Nit — §3.8's `StopAsync` line names the consequence for a job still running.
- Nit — §5 no longer cites `File.Replace`; one push with the Windows and macOS dispatch at the epic's end stands under the owner's rule, recorded as `Early CI: none`.
- Nit — leaving a job `Processing` after a timed-out stop is listed in Decision 5.
- Nit — `ContinueWithAsync` never checks its parent: a register row, not fixed here.
- Nit — the header's "inline execution" is dforge's execution mode and stands; `CLAUDE.md`'s older standing rule says plans are executed subagent-driven, and the difference is put to the owner at the spec review.
- Acceptance — every `high` rating stands, A1 to A38 are testable with the A14 wording, and A29 is the only content R64 does not need.
- Riskiest assumption — stands.
- Left to the owner — A6: restart the history empty (recommended), or throw as the job file does. A29: fail the chain on the client's cancel and on delete in every state (recommended), only for a job deleted while it ran, or leave it out and register it. The owner chose the recommended option for both at the spec review (decisions 6 and 7).
