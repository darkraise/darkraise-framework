# Jobs reliability: design notes for the spec

**Written 2026-12-06** at `1b7f4fd02` (`feat/framework-improvement`). Epic M2 #1 of
`docs/dforge/roadmaps/framework-improvement.md`, requirement R64 (audit defects D1 to D6). The spec is not written
yet; this file holds what the brainstorming session settled, so the next session writes the spec from it and asks
nothing again.

## Process

`Process: architectural, depth full — interface, risk` (`scripts/depth-route --spec-triggers interface,risk` printed
`depth=full reason=risk`). Settings are all at their defaults (`autoRun=on`), so the spec is written directly, then
self-review, the architecture critic, the Fable review, and the one stop: the spec review.

## Decisions (the owner's answers, quoted)

- Process: "Full dforge flow (Recommended)".
- First epic of the programme: "Jobs reliability (Recommended)".
- D1, an unreadable `jobs.json`, `recurring.json` or history file: "Restore last good copy (Recommended)". As
  offered: every write keeps the previous version as a backup; on corruption the corrupt file is kept under a unique
  name, the backup is restored (at most the last change is lost, so one job may run again), and the store throws
  only when no readable backup exists.
- D2 and D3, where the claim and heartbeat live: "On the record, hidden from EF (Recommended)". As offered:
  `JobRecord` gets internal `ClaimId` and `HeartbeatAt`, persisted by the file store and invisible to EF Core; the
  file store refuses an update whose claim no longer matches; workers renew a heartbeat through one new `IJobStorage`
  method with a default no-op, so the EF store compiles and behaves as today until M14.
- Finish: keep (`CLAUDE.md`: commit locally, keep the branch, no merge and no push unless told).
- Worktree: in-place (the programme spec's execution strategy: `../darkraise-framework-improvement` on
  `feat/framework-improvement`).
- Not asked yet, for the spec review: early CI on the uncovered platforms (Windows, macOS), recommended
  "No early run".

## Findings re-checked against the code at `65b949d2c`

No commit touched `src/Darkraise/Jobs` since the audit's `a9f07b16d`. All six defects hold.

- D1: `FileJobStorage.ReadJobsAsync` returns an empty dictionary on `JsonException` and copies to a fixed
  `.corrupted` name with `overwrite: true`. `ReadRecurringAsync` and `ReadHistoryAsync` have the same pattern, which
  the audit did not list. Writes already go through a temporary file and a rename.
- D2: `MaintenanceTask.SweepAbandonedJobsAsync` decides from `StartedAt` alone.
- D3: `FileJobStorage.UpdateJobAsync` compares only the state. `JobExecutor.MarkSucceeded` discards the result, and
  so do `MarkCancelled`, `MarkFailed`, `MarkUnregistered` and the shutdown re-enqueue, which the audit did not list.
- D4: `RecurringJobScheduler.EnqueueRecurringJobAsync` upserts unconditionally, then creates the job.
- D5: `JobExecutor.FailContinuationsAsync` fails direct continuations only.
- D6: `JobServer.StopAsync` cancels, then awaits every worker with no timeout.

## Constraint found while exploring

`Darkraise.Jobs.EFCore` belongs to the data programme and does not change before M14. `JobsDbContext` maps
`JobRecord` by convention (it configures only some properties) and `EfCoreJobStorage` creates tables with
`EnsureCreated`, so a new public property on `JobRecord` becomes a column that existing job databases lack. No test
anywhere references `EfCoreJobStorage`. `IJobStorage` has exactly two implementers in the repository: `FileJobStorage`
and `EfCoreJobStorage`.

## Probe (2026-12-06)

A scratch console app (`net10.0`, `PublishAot`, warnings as errors) serialised and deserialised a class with
`[JsonInclude] internal string? ClaimId` and `[JsonInclude] internal DateTime? HeartbeatAt` through a source-generated
`JsonSerializerContext`. Output: both values round-trip (the `DateTime` to the tick) and `typeof(Rec).GetProperties()`
lists only the public property. The EF Core half is unverified by a run: the convention ("all public properties with
a getter and a setter") is documented at https://learn.microsoft.com/ef/core/modeling/entity-properties. The spec's
riskiest assumption is that pair; the plan's first task verifies the EF half against the real `JobsDbContext` model
with a scratch probe that is not committed.

## Design, as far as it was worked out

**Durable JSON files (D1).** One internal helper in `Jobs/Storage` used for the three kinds of file.

- Write: temporary file, then `File.Replace(tmp, path, path + ".bak")` when the file exists, else `File.Move`. Every
  write follows a successful read under the same lock, so the backup is always content that parsed.
- Read: the main file parses, return it. Main and backup both missing: empty. Main missing and backup present (an
  interrupted replace): restore from the backup. Main unreadable (a `JsonException`, an empty file included): keep a
  copy as `<name>.corrupted-<first 16 hex of its SHA-256>`, skipped when that name exists, so each distinct
  corruption is kept once and polling cannot flood the folder; then restore from the backup when it parses, else
  throw a new public `JobStorageCorruptedException` naming the file and the kept copy, leaving the main file in place
  so every later operation throws until a person repairs or deletes it.
- History files: same routine. Open question for the spec review (rated `medium`): with no readable backup, should a
  history file restart empty (the corrupt copy kept) instead of throwing, because history is a log and a throw would
  stop the job it belongs to? Deleting a history file also deletes its backup.
- `FileJobStorage` has no logger (its constructor takes only `FileStorageOptions`); how a restore is reported is
  open.

**Claims and heartbeat (D2, D3).**

- `JobRecord`: internal `ClaimId` (a new id per fetch) and `HeartbeatAt`, both `[JsonInclude]`.
- `FileJobStorage.FetchNextJobAsync` sets both. `UpdateJobAsync` with expected state `Processing` succeeds only when
  the caller's `ClaimId` equals the persisted one, and clears both fields when the written state is not `Processing`.
  `JobClient.CancelAsync` and the sweep read the record fresh, so their updates carry the current claim and pass.
- `IJobStorage.RenewClaimAsync(JobRecord job, DateTime now, CancellationToken)` as a default interface method that
  returns true and does nothing. The file store sets `HeartbeatAt` on the persisted record alone (a whole-record
  write from the worker's copy would erase a `CancellationRequestedAt` set by `CancelAsync`) and returns false when
  the claim is gone.
- The executor renews every `AbandonedJobTimeout / 4` while the body runs, with no new option. A renewal that
  returns false cancels the job's token. Renewal stops at shutdown.
- The sweep compares `HeartbeatAt ?? StartedAt` with the timeout, so a store without claims is swept as today.
- Every `Mark*` method and the shutdown re-enqueue check `UpdateJobAsync`'s result: on false they log, write no
  history and touch no continuation.
- Tests drive time through a `TimeProvider` seam (`tests/Darkraise.Core.Tests/ManualClock.cs` is one), not through
  wall-clock waits.
- The EF store keeps D2 and D3 until M14: add a deferred row for it to the epic's register, its note naming M14's
  epic "EF Core bridge and job store".

**Recurring jobs (D4).** `IJobStorage.TryAdvanceRecurringJobAsync(RecurringJobRecord recurring, DateTime?
expectedNextExecutionAt, CancellationToken)` as a default interface method that upserts and returns true. The file
store compares the persisted `NextExecutionAt` under its lock (which is also a cross-process file lock) and returns
false on a mismatch; the scheduler creates the job only on true.

**Continuations (D5).** `FailContinuationsAsync` walks the whole chain below a failed, cancelled or unregistered
parent, iteratively, and checks each update's result before writing history and descending.

**Shutdown (D6).** `JobsOptions.ShutdownTimeout`, default 30 seconds. `StopAsync` cancels as today, waits for the
workers up to the timeout, then logs the jobs still running and returns. Such a job stays `Processing` in the store
and is recovered by the sweep once its heartbeat is older than `AbandonedJobTimeout`. The cancellation source is not
disposed while an abandoned worker still holds its token.

**Public surface added:** the two default interface methods, `JobsOptions.ShutdownTimeout`,
`JobStorageCorruptedException`. `JobRecord`'s public properties do not change; a reflection guard in
`tests/Darkraise.Tests` pins the list. Nothing under `src/Darkraise.Jobs.EFCore` changes.

**Out of scope:** P34 (the file store reads and rewrites every job per operation) is R83; D7 and the EF store are
M14.

## Acceptance statements drafted (all `test`; `high` unless marked)

1. `neg`: an unreadable `jobs.json` with a readable backup returns the backup's jobs, `jobs.json` holds them again,
   and a `jobs.json.corrupted-*` file holds the corrupt bytes.
2. `neg`: an unreadable `jobs.json` with no readable backup makes every operation throw
   `JobStorageCorruptedException`; the file is unchanged and exactly one kept copy exists after three operations.
3. Two different corruptions leave two kept copies.
4. `jobs.json` missing while its backup exists returns the backup's jobs.
5. Statements 1 and 2 hold for `recurring.json`.
6. `medium`: an unreadable history file with no readable backup is kept under its unique name and the history
   restarts empty. Q: restart empty, or throw as the job file does?
7. `neg`: a job whose claim was renewed within `AbandonedJobTimeout` is not re-enqueued by the sweep, however long
   ago it started.
8. A `Processing` job whose last heartbeat, or start when it never beat, is older than the timeout is re-enqueued.
9. A job that runs for three times `AbandonedJobTimeout` on a live server executes exactly once.
10. `neg`: after the sweep re-enqueued a job and a second worker fetched it, the first worker's success leaves the
    job `Processing` under the second claim, writes no history entry and enqueues no continuation.
11. `neg`: the same for the first worker's failure or cancellation: the retry count is unchanged and no
    continuation is failed.
12. When a renewal reports the claim lost, the job's cancellation token is cancelled.
13. `CancelAsync` on a `Processing` job still records the request and cancels the job.
14. `neg`: two schedulers over one file store and one due occurrence create exactly one job.
15. A store that does not override the two new methods still fires recurring jobs and is swept by `StartedAt`.
16. A chain parent, continuation, continuation: when the parent fails permanently, is cancelled or is unregistered,
    both continuations end `Failed` with a history entry and none stays `AwaitingParent`.
17. `StopAsync` returns within `ShutdownTimeout` when a job ignores cancellation; the job stays `Processing`.
18. `StopAsync` with jobs that observe cancellation re-enqueues them and returns when they end, as today.
19. A job left `Processing` by a timed-out stop is re-enqueued by the sweep once its heartbeat is older than the
    timeout.
20. `neg`: the public properties of `JobRecord` are exactly the twenty of today.
21. A new `FileJobStorage` over the same folder still refuses an update with a stale claim.
22. A `jobs.json` written before this change loads, and its `Processing` job is swept by `StartedAt`.

## What the next session does

1. Read `/root/.claude-alt/plugins/cache/darkraise/dforge/5.5.2/skills/brainstorming/SKILL.md` §Auto by default and
   its references (`spec-document.md`, `spec-self-review.md`, `architecture-critic.md`, `user-review-gate.md`).
2. Write `docs/dforge/specs/2026-12-06-jobs-reliability-design.md` from this file, open its requirement register
   (`**Covers:**` the spec; rows D1 to D6 and the deferred EF row), and set row 1 of
   `docs/dforge/registers/2026-12-06-m2-framework-improvement-core-defects.md` to `doing` with the spec as Assigned.
3. Self-review, critic, Fable review, then the spec review with the owner.
