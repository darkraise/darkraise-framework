# Job storage on the data module — design

**Written 2026-12-08.** Data programme epic 19 (`docs/dforge/registers/2026-11-28-data-programme.md` row 19; programme
spec `docs/dforge/specs/2026-11-28-data-module-design.md` R32: "A database-backed `IJobStorage` in core on this module,
passing the existing job-storage behaviour tests on PostgreSQL"). darkraise-framework at `e8b192580` (`master` with
epic 18 merged), branch `feat/data-job-storage` in `../darkraise-framework-ef`. Requirement register:
`docs/dforge/registers/2026-12-08-data-job-storage.md`.

**Status:** draft. Written at a session handoff from the brainstorm's findings. Still owed, in this order: the
spec self-review, the architecture critic, Fable's review, then the owner's spec review (§7 lists what is unverified).

**Execution strategy:** sequential — inline execution

**Depth:** full — risk

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-12-08).

1. **Process.** Full dforge flow, no fast-mode offer (owner, 2026-11-29). `Process: architectural, depth full —
   interface, risk`.
2. **Epic 18's merge.** `feat/data-bulk-concurrency` was finished and pushed at `b83016414`; push run 48030849361 and
   corpus dispatch 48030866382 were red only on other programmes' tests (Git `A12`, `PngApngQa a27` twice,
   `TestingPlatformToolingAcceptance` a1, a7, a10, a14), with every data step and the `Corpus tests` step green.
   Asked: merge now (recommended), stack this epic on the branch, or hold. Answer: **"Merge now (Recommended)"**.
   Gates 1 to 4 and 6 to 9 were green at `9101057ca`; `master` was fast-forwarded to `e8b192580` and this epic's
   branch cut from it.
3. **Which `IJobStorage` contract.** The improvement programme's finished, unmerged branch `auto/jobs-reliability`
   (`08d9ffd12`) adds `RenewClaimAsync`, `TryAdvanceRecurringJobAsync` and `RequeueAbandonedJobsAsync` to the
   interface and two internal properties, `ClaimId` and `HeartbeatAt`, to `JobRecord`. Asked: build on that contract
   (recommended) or on `master`'s. Answer: **"jobs-reliability's (Recommended)"**. This spec is written against
   that branch. **The plan is not written until `master` holds it**; merging it is the owner's call for that
   programme (an in-memory merge with this branch's base conflicts only in `CHANGELOG.md`).
4. **How a job is claimed.** Asked: a conditional update through the data module's public API (recommended), a
   line-by-line port of `EfCoreJobStorage`'s tracked save, or one raw PostgreSQL statement with
   `FOR UPDATE SKIP LOCKED` and `RETURNING`. Answer: **"Conditional update (Recommended)"**.
   **Approach:** inline - skip 3: the owner chose.
5. **Tables of the EF Core store.** Asked: own tables with no takeover (recommended) or take over a database
   `Darkraise.Jobs.EFCore` created. Answer: **"No, own tables (Recommended)"**: the store creates and owns its tables
   (an opt-in `AutoCreateTables`, with `TablePrefix` and `Schema` options); `Darkraise.Jobs.EFCore` is untouched.

Author's choices, not asked, for the spec review to overrule:

6. **One contract, two stores.** "The existing job-storage behaviour tests" are `FileJobStorageTests` (21 facts) and,
   on jobs-reliability, `FileJobStorageClaimTests` (9), both bound to `FileJobStorage` in `Darkraise.Core.Tests`.
   They stay where they are. Each is ported once to a store-independent contract case in `Darkraise.Data.Testing`,
   which runs against the database store on every announced PostgreSQL server and against `FileJobStorage` as a
   server-less row, in the xUnit host and in the NativeAOT app (§3.9).
7. **Row entities, not the records.** The model maps internal row types, never `JobRecord` itself (§3.3).
8. **The model key gains a variant.** `TablePrefix` and `Schema` vary per store, and the module caches one model per
   context type and provider. An internal hook adds a variant to that key (§3.4); no public API is added to the data
   module.
9. **Conditional writes are direct bulk statements.** No concurrency token is declared on the model (§3.5).

Early CI, `Finish:` and `Worktree:` are settled at the spec review. The owner's standing rules give
`Finish: merge` (a green data branch is merged into local `master`, 2026-11-29) and `Worktree: in-place` (data work
only in `../darkraise-framework-ef`).

## 1. Goal

A host of the Jobs module can keep its jobs in PostgreSQL through the data module, under the JIT and NativeAOT, with
several servers sharing one database: every job is claimed by exactly one worker, a lost claim cannot complete a job,
an abandoned job is re-enqueued once, and a recurring occurrence fires once.

## 2. Scope

In scope: a database-backed `IJobStorage` in core (`src/Darkraise/Jobs/Storage/Database`), its registration on
`JobsBuilder`, the model-key variant in the data module, the contract suite, documentation.

Out of scope:

- MySQL, SQL Server and SQLite. The store names no provider; each provider epic (21, 23, 26) adds the contract's rows
  for its servers and changes nothing in the store.
- `Darkraise.Jobs.EFCore`: untouched (programme non-goal). The improvement programme's R97 stays with M14.
- A database created by `Darkraise.Jobs.EFCore` is not taken over (decision 5). The stores share default table names;
  a host that runs both gives one a prefix or a schema.
- Migrations. The three tables' shape is frozen until D7 (epic 27): `EnsureCreatedAsync` runs no DDL once the tables
  exist, so a column added later would be missing from existing databases.
- Cancellation across servers stays process-local (`IJobCancellationSignal`), as `CLAUDE.md` says.
- `FOR UPDATE SKIP LOCKED`, `LISTEN`/`NOTIFY` wake-ups and a benchmark row: candidates for D8 (R42) when a
  measurement asks for them.
- The file store and the Jobs server change nothing.

## 3. Design

### 3.1 The public surface

Namespace `Darkraise.Jobs.Storage.Database`, every type `[Experimental("DRDATA001")]`:

```csharp
public static class DatabaseJobStorageRegistration
{
    public static JobsBuilder UseDatabaseStorage(
        this JobsBuilder builder,
        Action<DbContextOptionsBuilder<JobStorageContext>> configureDatabase,
        Action<DatabaseJobStorageOptions>? configureStorage = null
    );
}

public sealed class DatabaseJobStorageOptions
{
    public string TablePrefix { get; set; } = "";
    public string? Schema { get; set; }
    public bool AutoCreateTables { get; set; }
}

public sealed class JobStorageContext : DbContext; // internal constructor, no member of its own

public sealed class DatabaseJobStorage : IJobStorage
{
    public DatabaseJobStorage(DbContextOptions<JobStorageContext> options, DatabaseJobStorageOptions? storageOptions = null);
    public Task<bool> EnsureCreatedAsync(CancellationToken cancellationToken = default);
    // IJobStorage, with RenewClaimAsync, TryAdvanceRecurringJobAsync and RequeueAbandonedJobsAsync overridden
}
```

```csharp
container.AddJobs(o => o.WorkerCount = 4)
    .UseDatabaseStorage(db => db.UsePostgres(connectionString).EnableRetryOnFailure(), s => s.AutoCreateTables = true)
    .AddJob<MyJob>();
```

- `UseDatabaseStorage` builds the options, constructs the store and calls the existing public
  `JobsBuilder.UseStorage(IJobStorage)`. The host's delegate names the provider, so the store references no provider
  namespace and an application that never calls `UseDatabaseStorage` keeps the data module trimmed.
- `JobStorageContext` is public only because `UsePostgres` is generic over the context type and the host's delegate
  must name it. A context of this type built outside the store is not supported.
- `AutoCreateTables` creates the tables on the store's first operation, once per store, through
  `Database.EnsureCreatedAsync` (the module has no synchronous schema creation, so it cannot run inside
  `UseDatabaseStorage` as `UseEfCoreStorage` does). A failed creation is not remembered: the next operation tries
  again. `EnsureCreatedAsync` on the store does the same on demand and returns what the module returns.
- The store owns no connection source and is not disposable. Every method builds its own `JobStorageContext`, so the
  store is safe for concurrent calls. The clock is a `TimeProvider`, settable through an internal constructor as
  `FileJobStorage`'s is.

### 3.2 Layering

- The data module still references nothing in `Darkraise.Jobs` (README layer rule). `Darkraise.Jobs.Storage.Database`
  is the only namespace of `Darkraise.Jobs` that references `Darkraise.Data`; a guard test enforces it, so the Jobs
  module with the file store never roots the data module.
- The store uses the data module's public API, with one exception: the internal model-variant hook of §3.4.
- New public types sit in a folder whose `.editorconfig` makes CS1591 an error (gate 8):
  `src/Darkraise/Jobs/Storage/Database/.editorconfig` is added, since only `Business/Cqrs`, `Data`, `IO`,
  `Imaging/Codecs` and `Imaging/Pixels` have one today.

### 3.3 The model

Three internal entity types with public properties, mapped in `JobStorageContext.OnModelCreating` with the fluent
API only (`HasMaxLength`, the names form of `HasKey` and `HasIndex`: no IL2026):

| Row type | Table | Key | Columns beyond the record's |
|---|---|---|---|
| `JobRow` | `<prefix>Jobs` | `Id` `character varying(32)` | `ClaimId` `character varying(32)` null, `HeartbeatAt` `timestamp with time zone` null |
| `RecurringJobRow` | `<prefix>RecurringJobs` | `Id` `character varying(200)` | none |
| `JobHistoryRow` | `<prefix>JobHistory` | `Id` `bigint` identity | `JobId` `character varying(32)` not null, no foreign key |

- `JobRecord` cannot be mapped: `ClaimId` and `HeartbeatAt` are internal, and the model maps only properties with a
  public getter. A row type also keeps a public property added to `JobRecord` later from becoming a column silently
  (the hazard the jobs-reliability spec records for the EF store). A guard test fails when a property of
  `JobRecord`, `RecurringJobRecord` or `JobHistoryEntry` has no counterpart on its row type.
- Lengths only where a key or an index needs them, with `EfCoreJobStorage`'s values: job ids 32
  (`JobIdGenerator` writes a 32-character GUID), recurring ids 200. `ParentJobId` and `LastJobId` are 32,
  `RecurringJobId` 200. Every other string is `text` with no length, so a long error message cannot fail the write
  that completes a job (the EF store caps `LastError` at 4000). A value over a length is the server's error
  (SQLSTATE 22001), surfaced as the module's exception; nothing is truncated.
- `JobState` is stored as `integer`, `JobState?` too (named with `Property(...)`); `TimeSpan? Duration` as
  `interval`; every `DateTime` as `timestamp with time zone`.
- Indexes: `Jobs (State, CreatedAt, Id)`, `(State, ScheduledAt)`, `(State, NextRetryAt)`, `(ParentJobId)`;
  `JobHistory (JobId, Timestamp, Id)`.
- **Times.** The module refuses a `DateTime` whose `Kind` is not `Utc` for these columns, and the driver truncates
  ticks below a microsecond. The store therefore writes every time as a UTC instant truncated to the microsecond
  (`Local` converted, `Unspecified` taken as UTC), reads every time with `Kind` `Utc`, and where the contract writes
  a time back onto the caller's record (`RenewClaimAsync`) it writes the truncated value, so the record equals the
  row.
- **U+0000.** PostgreSQL refuses it in `text`. The store replaces it with U+FFFD in `LastError`,
  `LastErrorStackTrace` and a history entry's `Reason`, so an exception message holding it cannot fail the write that
  records a failure and leave the job to be re-run by the sweep.

### 3.4 The model key (data module change)

`ModelTable` keys a built model by `(context runtime type, provider.ModelKey)` (`src/Darkraise/Data/ModelTable.cs`).
`DbContext` gains `internal virtual object? ModelVariant => null`, and the key becomes
`(context type, provider.ModelKey, ModelVariant)`. `JobStorageContext` returns `(TablePrefix, Schema)`. Two stores
with different prefixes or schemas in one process then build two models; stores with equal options share one, with
its statement and query caches. Every other context keeps its key (`null`), so no golden SQL changes. Models are kept
for the life of the process, as today: one per distinct pair of options.

Rejected: no prefix and schema options (the owner's answer 5 names them); a public hook shaped after EF Core's
`IModelCacheKeyFactory` (no outside consumer asks for it; it would add a public type, a README section and a
porting-guide row).

### 3.5 The operations

Reads use `AsNoTracking` and copy rows to records. Inserts are `Add` and `SaveChangesAsync`. Every conditional write
is one **direct** `ExecuteUpdateAsync` or `ExecuteDeleteAsync` over a plain filter: under READ COMMITTED a direct
statement that waited on a row re-checks its predicate against the row's newest version, where a keyed one does not
(`src/Darkraise/Data/README.md` §Bulk updates and deletes). The store never uses a source that needs the keyed form
for a conditional write. Equality with a nullable value follows C# (`ClaimId == claim` matches two nulls), which the
translator's null semantics write.

| Method | Statements |
|---|---|
| `CreateJobAsync` | one `INSERT`. An id that exists throws the module's `DbUpdateException` (SQLSTATE 23505 inside), as `EfCoreJobStorage` does; the file store overwrites |
| `GetJobAsync` | one read by key |
| `UpdateJobAsync(job, expected)` | one update of every column `WHERE Id = id AND State = expected AND ClaimId = job.ClaimId`; true when one row changed. Staying `Processing`: `HeartbeatAt` becomes the later of the stored and the given one (a `CASE` in the set value), and after a success the store reads it back onto `job`. Leaving `Processing`: `ClaimId` and `HeartbeatAt` are written null and cleared on `job` |
| `DeleteJobAsync` | one delete by key; history rows stay, as in both existing stores |
| `GetJobsByStateAsync` | `State`, newest first, then `Id`; a negative `skip` is 0; `take <= 0` returns empty with no I/O |
| `FetchNextJobAsync` | §3.6 |
| `RenewClaimAsync(job, now)` | one update of `HeartbeatAt` `WHERE Id AND State = Processing AND ClaimId = job.ClaimId`; on one row, `job.HeartbeatAt = now` |
| `GetDueScheduledJobsAsync`, `GetJobsReadyForRetryAsync`, `GetContinuationsAsync` | one read each with the file store's predicate and order, `Id` as the last order key |
| `FetchAndEnqueueDueScheduledJobsAsync(now)` | one read of the due rows, then per row one update `State = Enqueued WHERE Id AND State = Scheduled`; a row another poller took is left out of the result and affects no other row |
| `GetStatisticsAsync` | one grouped count by `State` and one count of recurring jobs (two statements, not one snapshot) |
| `UpsertRecurringJobAsync` | an update by key; when no row changed, an insert; when the insert meets SQLSTATE 23505 (a concurrent insert), the update once more |
| `TryAdvanceRecurringJobAsync(r, expected)` | one update of every column `WHERE Id AND NextExecutionAt = expected`; true when one row changed |
| `GetRecurringJobAsync`, `GetAllRecurringJobsAsync` (by `Id`), `DeleteRecurringJobAsync` | one statement each |
| `AddHistoryEntryAsync`, `GetJobHistoryAsync` | one insert; one read by `JobId` ordered by `Timestamp`, then `Id`. No per-job cap (the file store's `MaxHistoryEntriesPerJob` has no counterpart, as in the EF store) |
| `PurgeJobsAsync` | in batches of 1,000 ids read with the file store's purge predicate: in one transaction, delete the jobs `WHERE Id = ANY(ids) AND <the predicate again>`, then the history rows of those ids whose job no longer exists. A job that left the predicate between the read and the delete keeps its row and its history. Returns the jobs deleted |
| `RequeueAbandonedJobsAsync(before)` | one read of the `Processing` rows whose `HeartbeatAt ?? StartedAt` is at or before `before`, then per row one update `WHERE Id AND State = Processing AND ClaimId = <read> AND (HeartbeatAt ?? StartedAt) <= before` writing `Enqueued` and nulls to `StartedAt`, `ServerName`, `CancellationRequestedAt`, `ClaimId`, `HeartbeatAt`; a row renewed in between fails the predicate and is not re-enqueued. Returns the rows it changed, as stored |

### 3.6 Claiming a job

1. Read the ids of the 8 oldest `Enqueued` jobs (`CreatedAt`, then `Id`). None: return null.
2. For each id in order: `UPDATE … SET State = Processing, StartedAt = now, ServerName, ClaimId = <new 32-character
   GUID>, HeartbeatAt = now WHERE Id = id AND State = Enqueued`. One row: read the job `WHERE Id AND ClaimId = <that
   claim>` and return it (a second read, so the record holds the row as stored, not the candidate read's copy). No
   row: another worker took it; try the next id.
3. All 8 lost: read again from step 1, at most 4 reads (32 lost races) per call, then return null. Each lost race
   means another worker claimed a job, so a null under contention is not a stall: the worker polls again.

A claim whose connection broke after the statement was sent is never retried blindly by the module (outcome
unknown), and the exception propagates. If the server applied it, the job is `Processing` under a claim nobody holds;
its heartbeat is never renewed and `RequeueAbandonedJobsAsync` re-enqueues it.

### 3.7 Errors

- A null argument throws `ArgumentNullException` before any I/O.
- A database failure propagates as the data module throws it (`DatabaseException` family, `DbUpdateException` for a
  failed insert); the store catches only the upsert's SQLSTATE 23505. `OperationCanceledException` is never wrapped.
- Retries are the host's choice through `EnableRetryOnFailure` on the options it builds.
- No exception message or log line the store adds carries a job id, an argument, an error text or another value
  (gate 9).

### 3.8 Documentation

- A README section for the store with a sample held by a test between `// README:<name>` markers (gate 8). Unverified:
  which README it belongs in (`src/Darkraise/Data/README.md`, or a new one beside the store).
- `CLAUDE.md`: the Jobs entry and pattern, the Data entry, the namespace list, the server-less row count of
  `darkraise-data-tests` (13 today) and the suite sizes.
- Notes on programme register rows 21, 23 and 26 (run the contract's rows on the provider), 27 (the frozen row
  shape) and 29 (`SKIP LOCKED` as a candidate).

### 3.9 Testing

- **Contract** (`tests/Darkraise.Data.Testing/Jobs`): one case per existing test of the two file-store test classes,
  same arrange, act and assert, written against a store factory. Rows: every case against `DatabaseJobStorage` per
  PostgreSQL server (each in its own schema), and against `FileJobStorage` as server-less rows. File-only tests
  (`A_file_written_before_the_claim_loads_and_requeues_by_StartedAt`) are on a named list with their reason. A guard
  test reads the two test files' fact names and fails on one that is neither a contract case nor on that list.
- **Concurrency rows** (PostgreSQL): 16 concurrent fetchers over 4 stores and 200 jobs claim each job exactly once;
  a renewal racing a requeue ends in one of the two legal states; of two `TryAdvanceRecurringJobAsync` calls with the
  same expectation one returns true; two concurrent `FetchAndEnqueueDueScheduledJobsAsync` calls return each due job
  once between them; an update under a stale state or claim changes nothing.
- **Golden SQL** (xUnit, no server): the text of each conditional write, each in the direct form with every value a
  parameter.
- **Model**: the `CREATE TABLE` texts for the default options and for a prefix with a schema; two stores with
  different prefixes in one process use their own tables; the row-and-record parity guard; the layering guard.
- **End to end**: a `JobServer` over the store on PostgreSQL runs an enqueued job to `Succeeded`, and two servers on
  one database run each of 50 jobs once, through `AddJobs().UseDatabaseStorage(...)`, in both hosts.
- **NativeAOT**: the data test app publishes with zero warnings and runs every row above that is a behaviour row; the
  data floors of both workflows and the tools tests that pin them are raised.

### 3.10 Gates and delivery

Gates 1 to 3 always; 4 and 5 (programme paths); 6 (workflow files change with the floors); 8 (four new public types);
9 (no connection opened outside the module's rent; no value in a message; every value a parameter; nothing adapted
from EF Core or Hangfire). Gate 7 does not apply: no parser of server bytes changes. Commits are local; the branch is
pushed for CI once, at the end.

Delivery order: the plan's first task (§5); the model key variant; the model and schema creation; reads and inserts;
conditional writes and the claim; the contract and concurrency rows; registration and end to end; documentation.

## 4. Acceptance

Draft. Statements rated `medium` carry the question the spec review settles.

A1. [test, high] Every contract case ported from `FileJobStorageTests` and `FileJobStorageClaimTests` passes against `DatabaseJobStorage` on PostgreSQL 14 and 18, in the xUnit host and in the NativeAOT app, and against `FileJobStorage`.
A2. [test, neg, high] A fact added to either file-store test class with no contract case of its name, and absent from the file-only list, fails a guard test that names it.
A3. [test, high] Sixteen concurrent `FetchNextJobAsync` loops over four stores and 200 enqueued jobs return every job exactly once, each with `State` `Processing`, its own `ClaimId`, `HeartbeatAt` equal to `StartedAt`, and the given server name.
A4. [test, neg, high] `UpdateJobAsync` with a stale expected state, or with a record whose `ClaimId` differs from the stored one, returns false and changes no column of the row.
A5. [test, high] `UpdateJobAsync` that leaves `Processing` stores null `ClaimId` and `HeartbeatAt` and clears them on the record; one that stays `Processing` stores the later of the stored and the given heartbeat.
A6. [test, high] `RenewClaimAsync` changes only `HeartbeatAt`, on the row and on the record, and returns false once the job is gone, is no longer `Processing`, or carries another claim.
A7. [test, high] `RequeueAbandonedJobsAsync` re-enqueues exactly the `Processing` jobs whose heartbeat, or start time when they have none, is at or before the threshold, clears their start time, server name, cancellation request and claim, and returns them as stored.
A8. [test, neg, high] A renewal that commits between the sweep's read and its write keeps the job `Processing` under its claim: the job is not in the sweep's result.
A9. [test, high] Of two `TryAdvanceRecurringJobAsync` calls that read the same `NextExecutionAt`, one returns true and stores its record, the other returns false and writes nothing; a call for a deleted recurring job returns false and creates no row.
A10. [test, high] Two concurrent `FetchAndEnqueueDueScheduledJobsAsync` calls return each due job once between them, and every returned job is `Enqueued` in the table.
A11. [test, high] `PurgeJobsAsync` deletes the jobs the file store's predicate names together with their history, returns their number, and keeps both the row and the history of a job that left the predicate before the delete.
A12. [test, high] The golden text of every conditional write (`UpdateJobAsync`, the claim, `RenewClaimAsync`, the scheduled transition, `TryAdvanceRecurringJobAsync`, the requeue, the purge) is a direct `UPDATE` or `DELETE` with every value a parameter.
A13. [test, neg, high] No conditional write of the store is in the keyed form (`UPDATE … FROM (SELECT …)`).
A14. [test, high] With `AutoCreateTables`, the first operation on an empty database creates three tables with the columns, store types, keys and indexes of §3.3; with `TablePrefix = "app_"` and `Schema = "jobs"` they are `jobs.app_Jobs`, `jobs.app_RecurringJobs` and `jobs.app_JobHistory`.
A15. [test, high] Two stores with different `TablePrefix` values in one process each read and write only their own tables; two with equal options share one built model.
A16. [test, neg, high] Without `AutoCreateTables` and without `EnsureCreatedAsync`, the store runs no DDL, and an operation on a database without the tables throws the module's exception.
A17. [test, medium] `AutoCreateTables` creates the tables on the store's first operation, not inside `UseDatabaseStorage`. Q: is creation on first use right, given that the module has no synchronous schema creation, or should the host always call `EnsureCreatedAsync` itself?
A18. [test, medium] `FetchNextJobAsync` returns null after 32 lost races in one call even when jobs remain enqueued. Q: is a bounded give-up right, or should the call keep trying until it claims a job or finds none?
A19. [test, medium] A `LastError`, `LastErrorStackTrace` or history `Reason` holding U+0000 is stored with U+FFFD in its place. Q: replace the character, or let the write fail as the server refuses it?
A20. [test, high] A time written with `Kind` `Local` or `Unspecified` is stored as a UTC instant and read back with `Kind` `Utc`, truncated to the microsecond; a time compared in a predicate is truncated the same way, so a threshold equal to a stored time matches it.
A21. [test, high] A `LastError` of 100,000 characters round-trips through `UpdateJobAsync`.
A22. [test, high] `GetJobsByStateAsync` pages newest first with `Id` as the tie-break; `take <= 0` returns an empty list and sends no statement.
A23. [test, high] `CreateJobAsync` with an id that exists throws `DbUpdateException` and leaves the stored job unchanged; `UpsertRecurringJobAsync` called concurrently for one new id stores one row and throws nothing.
A24. [test, high] A `JobServer` built with `AddJobs().UseDatabaseStorage(db => db.UsePostgres(...), s => s.AutoCreateTables = true)` runs an enqueued job to `Succeeded` with its history, and two servers on one database run each of 50 jobs exactly once, in both hosts.
A25. [test, neg, high] No type of `Darkraise.Jobs` outside `Darkraise.Jobs.Storage.Database` references a `Darkraise.Data` namespace, and no type of `Darkraise.Data` references `Darkraise.Jobs`.
A26. [test, neg, high] A public or internal instance property of `JobRecord`, `RecurringJobRecord` or `JobHistoryEntry` with no counterpart on its row type fails a guard test that names it.
A27. [test, high] The NativeAOT publish of the data test app reports zero trim and AOT warnings, and its run and the xUnit `Category=Database` run have the same total and skipped counts.
A28. [test, neg, high] The golden SQL of epics 12 to 18 is byte-identical: a context that does not override the model variant builds the model and the statements it built before.
A29. [test, neg, high] No exception message or log line added by the store holds a job id, an argument, an error text or a time.
A30. [test, high] The README sample for the store equals the test body between its markers, and each new public type carries doc comments in a folder where CS1591 is an error.

## 5. Riskiest assumption

That every statement of §3.5 and §3.6 translates to the **direct** form through the public LINQ API and publishes
with NativeAOT with zero warnings: a 22-column `ExecuteUpdateAsync` with a conditional set value, null set values for
nullable `DateTime`, enum and string columns, a `HeartbeatAt ?? StartedAt` predicate, an array `Contains`, and a
correlated `!Jobs.Any(...)` inside `ExecuteDeleteAsync`.

unverified — the plan's first task verifies it: it writes those statements against the real model, pins their golden
texts, runs them on PostgreSQL 14 and 18 and publishes the data test app, before anything is built on them. A
statement that falls to the keyed form or is refused is redesigned there (a narrower predicate, or the owner is asked
about raw SQL for that one statement).

Evidence for the part that does not need code: the single-winner property of step 2 of §3.6 rests on PostgreSQL's
READ COMMITTED rule that an `UPDATE` which waited re-evaluates its `WHERE` on the updated row
(https://www.postgresql.org/docs/current/transaction-iso.html#XACT-READ-COMMITTED), and on the module writing a plain
filter as a direct statement (`src/Darkraise/Data/README.md` §Bulk updates and deletes, "Two forms"); conditional and
coalesce expressions translate (`src/Darkraise/Data/Query/ExpressionTranslator.cs`, `Conditional` and `Coalesce`).

## 6. Prerequisite

`master` must hold `auto/jobs-reliability` before the plan is written (decision 3). Until then this branch has no
`RenewClaimAsync`, `ClaimId` or `HeartbeatAt` to build on. When it merges, this branch merges `master` (gate 1).

## 7. Not yet verified (for the self-review and the critic)

- How the behaviour suite gives a test its own schema (`oracle.Scope.Schema` in
  `tests/Darkraise.Data.Testing/Behaviour/Postgres/ConcurrencyTokens.cs`), and so how a contract row isolates its
  tables.
- Whether `PngApngQaAcceptanceTests.a27` counts the new public types against a folder list that needs the new
  `.editorconfig` registered somewhere.
- What the driver does with U+0000 in a `text` parameter (A19 assumes the server refuses it).
- Whether a transaction in `PurgeJobsAsync` must run through the context's execution strategy under
  `EnableRetryOnFailure`.
- Whether the Jobs server's loops already survive an exception from a storage call (a database outage must not end a
  worker).
- The CI configuration read (`ci.yml`, `portable-tests.yml`, `publish.yml`; Windows Git Bash and macOS uncovered on
  this host, as in epic 18's plan) and the early-CI question for the spec review.
