# Job storage on the data module — design

**Written 2026-12-08.** Data programme epic 19 (`docs/dforge/registers/2026-11-28-data-programme.md` row 19; programme
spec `docs/dforge/specs/2026-11-28-data-module-design.md` R32: "A database-backed `IJobStorage` in core on this module,
passing the existing job-storage behaviour tests on PostgreSQL"). darkraise-framework at `e8b192580` (`master` with
epic 18 merged), branch `feat/data-job-storage` in `../darkraise-framework-ef`. Requirement register:
`docs/dforge/registers/2026-12-08-data-job-storage.md`.

**Status:** approved by the owner on 2026-12-08, after the self-review, the architecture critic and Fable's review
(`## Critic findings`, `## Review rulings`). §7 records what was checked against the code on 2026-12-08.

**Execution strategy:** sequential — inline execution

**Depth:** full — risk

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-12-08).

1. **Process.** Full dforge flow, no fast-mode offer (owner, 2026-11-29). `Process: architectural, depth full —
   interface, risk` (the depth's reason is `risk`).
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

6. **One contract, two stores.** "The existing job-storage behaviour tests" are the tests that call only
   `IJobStorage` members on a store and assert nothing about its files: `FileJobStorageTests` (21 facts), on
   jobs-reliability `FileJobStorageClaimTests` (9), and the storage theory
   `TryAdvance_is_refused_when_the_record_moved_or_is_gone` of `RecurringJobSchedulerTests` (2 rows), all bound to
   `FileJobStorage` in `Darkraise.Core.Tests`.
   They stay where they are. Each is ported once to a store-independent contract case in `Darkraise.Data.Testing`,
   which runs against the database store on every announced PostgreSQL server, in the xUnit host and in the NativeAOT
   app, and against `FileJobStorage` in the xUnit host only, as the check that the port is faithful (§3.9).
7. **Row entities, not the records.** The model maps internal row types, never `JobRecord` itself (§3.3).
8. **The model key gains a variant.** `TablePrefix` and `Schema` vary per store, and the module caches one model per
   context type and provider. An internal hook adds a variant to that key (§3.4); no public API is added to the data
   module.
9. **Conditional writes are direct bulk statements.** No concurrency token is declared on the model (§3.5).

The owner's answers at the spec review (2026-12-08):

10. **A17, table creation on first use.** Asked: right, wrong or not sure. Answer: **"Right (Recommended)"**.
11. **A18, the claim's bounded give-up.** Answer: **"Right (Recommended)"**.
12. **A19, replacing U+0000 and lone surrogates in failure texts.** Answer: **"Right (Recommended)"**.
13. **Early CI.** Windows Git Bash and macOS are uncovered on this host. Asked: no early run (recommended), after the
    first task, or midway. Answer: **"No early run (Recommended)"**.
14. **The prerequisite merge.** `master` does not hold `auto/jobs-reliability`. Asked: the owner handles it
    (recommended), merge it now locally, or hold the epic. Answer: **"Merge it now, locally"**: run that branch's
    merge gates, merge it into local `master` in the primary checkout without pushing, merge `master` into this
    branch, and stop with a report if a gate is red or the merge conflicts beyond `CHANGELOG.md`.
15. **Approval.** **"Approve and run unattended"**.
16. **The prerequisite merge's red gate (2026-12-09).** `auto/jobs-reliability` (`08d9ffd12`) was merged with `master`
    on a branch `feat/jobs-reliability` (conflict only in `CHANGELOG.md`) and gated there: gates 1 to 4 green at
    `c46983c3f` (base `e8b192580`) and again at `1f8345c92` (base `abf1bb1a2`, after `master` took the simple-formats
    merge); gate 5 red in push runs 48107836929 and 48116777792 on Git `A12`, `TestingPlatformToolingAcceptance` a1,
    a7, a10 and a14 (which rerun it) and `PngApngQaAcceptanceTests` a27 twice, whose list of files without a CS1591
    folder grew by four Jobs files (`JobCancellationSignal.cs`, `JobsOptions.cs`, `FileJobStorage.cs`,
    `JobStorageCorruptedException.cs`); every Jobs test passed in both framework hosts (4,566 tests, the one failure
    Git `A12`) and every data step was green. Gates 6, 7 and 9 did not apply. Gate 8 is unmet for
    `JobStorageCorruptedException`, because `src/Darkraise/Jobs` has no `.editorconfig` that makes CS1591 an error
    (row 16 of `docs/dforge/registers/2026-12-06-jobs-reliability.md`, deferred there as the owner's decision).
    Asked: merge anyway (recommended), fix the Jobs documentation gate first, or hold. Answer:
    **"Merge anyway (Recommended)"**. Local `master` holds the branch at `98775d492` (not pushed): `master` had moved
    once more by a documentation commit (`d4a6e7dbf`, four files under `docs/dforge`), so the merge was made on
    `master` itself and its tree differs from the tree of run 48116777792 only in those four files. This branch
    merged `master` at `1102ba597`.

Early CI: none

Finish: merge

Worktree: in-place

`Finish:` and `Worktree:` follow the owner's rules of 2026-11-29 (merge a green data branch into local `master`; data
work only in `../darkraise-framework-ef`).

## 1. Goal

A host of the Jobs module can keep its jobs in PostgreSQL through the data module, under the JIT and NativeAOT, with
several servers sharing one database: every job is claimed by exactly one worker, a lost claim cannot complete a job,
an abandoned job is re-enqueued once, and a recurring occurrence is advanced by one server only, so it fires at most
once. It fires exactly once only when the Jobs server's two calls both succeed: `RecurringJobScheduler` advances the
recurring job and then creates the job, and a storage failure between them loses that occurrence. That is the Jobs
server's behaviour with every store and is not changed here (§2, §7).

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
  exist, so a column added later would be missing from existing databases. Until then a change of shape is a breaking
  change that ships with the `ALTER TABLE` text a host runs by hand, in the store's README and the changelog (§3.3
  says how the parity guard meets this rule). No shape marker is written: epic 27 has to adopt a database that
  `EnsureCreatedAsync` made for any model, and a version-1 store is recognizable by its columns.
- The recurring scheduler's lost occurrence (§1). The fix belongs to the Jobs server and needs a contract change: a
  create-if-absent member on `IJobStorage` (false when the id exists; the file store's `CreateJobAsync` overwrites),
  called with an id of at most 32 characters derived from the recurring id and the occurrence, before the advance.
  It is recorded as a deferred row of this epic's register for the improvement programme, beside two more hazards
  of the Jobs server (§3.7), and the store's README states all three.
- Cancellation across servers stays process-local (`IJobCancellationSignal`), as `CLAUDE.md` says.
- `FOR UPDATE SKIP LOCKED`, `LISTEN`/`NOTIFY` wake-ups and a benchmark row: candidates for D8 (R42) when a
  measurement asks for them.
- The file store and the Jobs server keep their behaviour. The Jobs module gains one internal registration method
  (§3.1), and three comments that name the file store as the only store with claims are reworded (`JobRecord`'s
  `ClaimId` and `HeartbeatAt`, `IJobStorage.UpdateJobAsync`'s remarks, the "writing this directory" warning in
  `JobExecutor`).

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

public sealed class JobStorageContext : DbContext; // internal constructor, no public member of its own

public sealed class DatabaseJobStorage : IJobStorage
{
    public DatabaseJobStorage(DbContextOptions<JobStorageContext> options, DatabaseJobStorageOptions? storageOptions = null);
    public Task<bool> EnsureCreatedAsync(CancellationToken cancellationToken = default);
    // IJobStorage, with RenewClaimAsync, TryAdvanceRecurringJobAsync and RequeueAbandonedJobsAsync overridden
}
```

```csharp
container.AddJobs(o => o.WorkerCount = 4)
    .UseDatabaseStorage(db => db.UsePostgres(connectionString), s => s.AutoCreateTables = true) // retries are on
    .AddJob<MyJob>();
```

- `UseDatabaseStorage` registers the store through a factory, as `ConfigureFileStorage` registers the file store:
  `JobsBuilder` gains an internal `UseStorage(Func<IServiceResolver, IJobStorage>)`, which replaces the file store's
  factory that `AddJobs` registered. Both delegates run when the store is first resolved, not inside
  `UseDatabaseStorage`, so a delegate that throws surfaces at the first resolve of `IJobServer` or `IJobClient`. The
  factory builds the options: before the host's delegate it calls `EnableRetryOnFailure()` and, when the container
  has an `ISimpleLoggerFactory`, sets its logger of category `Darkraise.Data.DbContext`, so the host's own
  `EnableRetryOnFailure(...)` (a count of 0 turns retries off) and `UseLogger` replace them. It gives the store the
  `Jobs.Storage` logger the file store gets. Retries are on by default because one dropped connection on an outcome
  write otherwise leaves a finished job `Processing` until the sweep and runs it again (§3.7). The host's delegate names the provider, so the store
  references no provider namespace and an application that never calls `UseDatabaseStorage` keeps the data module
  trimmed. A host that builds the store itself passes it to the existing `UseStorage(IJobStorage)`; the public
  constructor takes no logger and keeps the options as the host built them, retries included, and its doc comment
  says so. `DatabaseJobStorageOptions` is copied when the store is built; a null `TablePrefix` is the empty prefix
  and an empty `Schema` is no schema.
- The database's default isolation level must be READ COMMITTED, PostgreSQL's default: every single-winner argument
  of §3.5 and §3.6 rests on a waiting statement re-checking its predicate. Under a raised
  `default_transaction_isolation` no job is claimed twice, but a lost race is the server's error (SQLSTATE 40001)
  instead of a zero row count: with retries on, the module treats it as transient and the retried statement returns
  zero rows; with retries off it is thrown from the storage call. The store's own transactions begin at
  `ReadCommitted` explicitly.
- `JobStorageContext` is public only because `UsePostgres` is generic over the context type and the host's delegate
  must name it. A context of this type built outside the store is not supported.
- `AutoCreateTables` creates the tables on the store's first operation, once per store, through
  `Database.EnsureCreatedAsync` (the module has no synchronous schema creation, so it cannot run inside
  `UseDatabaseStorage` as `UseEfCoreStorage` does). A failed creation is not remembered: the next operation tries
  again. `EnsureCreatedAsync` on the store does the same on demand and returns what the module returns. The module's
  rules apply unchanged (`src/Darkraise/Data/README.md` §Schema creation): it looks only at the model's own three
  tables, so other tables in the database do not matter; it creates the schema the options name when it is missing;
  servers that start together are serialized by the module's advisory lock, so one creates and the others find the
  tables; and a database holding some of the three tables but not all throws `InvalidOperationException` naming them,
  on every operation until the host repairs it. When the tables already exist, the store's `EnsureCreatedAsync` and
  the first-use path then run one read that names `ClaimId` and `HeartbeatAt`; SQLSTATE 42703 from it becomes an
  `InvalidOperationException` saying that the tables are not this store's (the likely cause: `Darkraise.Jobs.EFCore`
  made them) and naming the remedy, `TablePrefix` or `Schema`. First use is gated inside the store: one caller runs
  the check and the others wait for it; a first caller that is cancelled or fails does not fail the waiting callers,
  the next of which runs the check; a call that returns before any I/O (a null argument, `take <= 0`) does not
  enter the gate. Creation on first use never fails a host's start-up, so a wrong connection string or a
  role without `CREATE` shows only as an error from each server loop on each interval; the fail-fast path is the
  host calling `EnsureCreatedAsync` on the store before `IJobServer.StartAsync`, and the README sample shows it.
- The store owns no connection source and is not disposable. Every method builds its own `JobStorageContext`, so the
  store is safe for concurrent calls. The clock is a `TimeProvider`, settable through an internal constructor as
  `FileJobStorage`'s is.

### 3.2 Layering

- The data module still references nothing in `Darkraise.Jobs` (README layer rule). `Darkraise.Jobs.Storage.Database`
  is the only namespace of `Darkraise.Jobs` that references `Darkraise.Data`; a guard test enforces it, so the Jobs
  module with the file store never roots the data module.
- The store uses the data module's public API, with one exception: the internal model-variant hook of §3.4. Of the
  Jobs module it uses, beyond the public contract, the internal `ClaimId` and `HeartbeatAt` of `JobRecord` and the
  internal registration method of §3.1.
- New public types sit in a folder whose `.editorconfig` makes CS1591 an error (gate 8):
  `src/Darkraise/Jobs/Storage/Database/.editorconfig` is added, since only `Business/Cqrs`, `Data`, `IO`,
  `Imaging/Codecs` and `Imaging/Pixels` have one today. Nothing registers the folder: the documentation guard
  (`PngApngQaAcceptanceTests`, A27) walks up from each file with an added public declaration to the nearest
  `.editorconfig` that sets the rule.
- The store's files are outside `src/Darkraise/Data`, so guard G8 (one `Darkraise.Data` namespace per file there) does
  not see them, and the data module's layer table gains no row: the table lists what the module may reference, and the
  module references nothing new.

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
  `JobRecord`, `RecurringJobRecord` or `JobHistoryEntry` has no counterpart on its row type and is not on the guard's
  list of properties the store does not persist, each with its reason (empty today). Its failure message states the
  rule of §2: a new record property is either listed there or becomes a column, which is a breaking change of shape
  for databases already created.
- Lengths only where a key or an index needs them, with `EfCoreJobStorage`'s values: job ids 32
  (`JobIdGenerator` writes a 32-character GUID), recurring ids 200. `ParentJobId` and `LastJobId` are 32,
  `RecurringJobId` 200. Every other string is `text` with no length, so a long error message cannot fail the write
  that completes a job (the EF store caps `LastError` at 4000). A value over a length is the server's error
  (SQLSTATE 22001), surfaced as the module's exception; nothing is truncated.
- `JobState` is stored as `integer`, `JobState?` too (named with `Property(...)`); `TimeSpan? Duration` as
  `interval`; every `DateTime` as `timestamp with time zone`.
- Indexes: `Jobs (State, CreatedAt, Id)` (the claim, the state pages), `(State, ScheduledAt)`,
  `(State, NextRetryAt)`, `(State, CompletedAt)` (the purge) and `(ParentJobId)`; `JobHistory (JobId, Id)`. This set
  is final and part of the frozen shape: the plans of the bounded reads on a populated table (§5, 2026-12-09) hold no
  sequential scan on PostgreSQL 14 or 18, so nothing was added or changed. The module writes `NULLS FIRST` for an
  ordering on a nullable column, which an ordinary index does not order (README §Queries); `(State, ScheduledAt)` and
  `(State, NextRetryAt)` therefore bound the rows of the due and the retry read, and the server sorts the rows the
  bound leaves. The pinned `CREATE TABLE` texts (A14) are the freeze's check for types and indexes.
- **Times.** The module refuses a `DateTime` whose `Kind` is not `Utc` for these columns, and the driver truncates
  ticks below a microsecond. The store therefore writes every time as a UTC instant truncated to the microsecond
  (`Local` converted, `Unspecified` taken as UTC), converts every time it compares in a predicate the same way (a
  threshold, an expected `NextExecutionAt`), reads every time with `Kind` `Utc`, and where the contract writes a time
  back onto the caller's record (`RenewClaimAsync`) it writes the truncated value, so the record equals the row.
- **U+0000 and lone surrogates.** PostgreSQL `text` cannot store U+0000, and UTF-8 cannot carry a lone surrogate
  (an exception message cut inside a surrogate pair has one); the driver refuses a string parameter holding either
  before a byte is sent (`ArgumentException`, `src/Darkraise/Data/Drivers/Postgres/Types/TextCodec.cs`). The store
  replaces each with U+FFFD in `LastError`, `LastErrorStackTrace` and a history entry's `Reason`. Otherwise the write
  that records a failure fails itself, the job stays `Processing`, the sweep re-enqueues it, and it runs and fails
  the same way on every sweep without ever becoming `Failed`. Every other string (`SerializedArgs`, type names, ids,
  `ServerName`, `CronExpression`) is the host's own value and is not altered: one holding such a character fails the
  write with the driver's exception.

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
for a conditional write. Two methods hold a transaction, each of two statements: a purge batch, and `UpdateJobAsync`
of a record whose state is `Processing`. They begin it at `ReadCommitted` inside
`Database.CreateExecutionStrategy().ExecuteAsync`, with a context created per attempt, as the module requires once
retries are on (README §Saving, Retries). No transaction holds more: inside one, every bulk statement takes a
savepoint, and the module documents more than 64 of them as a performance cliff for the whole server (README §Saving,
Transactions). Equality with a
nullable value follows C# (`ClaimId == claim` and
`NextExecutionAt == expected` match a NULL column when the value is null), which the translator writes as `IS NULL`
(README §Queries, Null semantics).

| Method | Statements |
|---|---|
| `CreateJobAsync` | one `INSERT`. An id that exists throws the module's `DbUpdateException` (SQLSTATE 23505 inside), as `EfCoreJobStorage` does; the file store overwrites |
| `GetJobAsync` | one read by key |
| `UpdateJobAsync(job, expected)` | one update of every column but `Id` `WHERE Id = id AND State = expected AND ClaimId = job.ClaimId`; true when one row changed. When `job.State` is `Processing`, whatever `expected` is: `HeartbeatAt` becomes the later of the stored and the given one, a null on either side yielding the other (a `CASE` in the set value), and the store reads the stored value back in the same transaction as the update, where the row is locked, so it is the value written, and assigns it to `job` only after the commit succeeded. When `job.State` is any other state: one statement, no transaction; `ClaimId` and `HeartbeatAt` are written null and, after a success, cleared on `job`. A false result leaves `job` as it was given |
| `DeleteJobAsync` | one delete by key; history rows stay, as in both existing stores |
| `GetJobsByStateAsync` | `State`, newest first, then `Id` descending (one backward scan of the index); a negative `skip` is 0; `take <= 0` returns empty with no I/O |
| `FetchNextJobAsync` | §3.6 |
| `RenewClaimAsync(job, now)` | one update of `HeartbeatAt` `WHERE Id AND State = Processing AND ClaimId = job.ClaimId`; on one row, `job.HeartbeatAt = now` |
| `GetDueScheduledJobsAsync`, `GetJobsReadyForRetryAsync`, `GetContinuationsAsync` | one read each with the file store's predicate and order, `Id` as the last order key |
| `FetchAndEnqueueDueScheduledJobsAsync(now)` | one read of at most 1,000 due rows (`ScheduledAt`, then `Id`), then per row one update on its own, as the claim's is: `State = Enqueued WHERE Id AND State = Scheduled AND ScheduledAt <= now`; a row another poller took, or one rescheduled past `now` in between, is left out of the result. Due rows beyond the bound wait for the next poll. A failure midway: below |
| `GetStatisticsAsync` | one grouped count by `State` and one count of recurring jobs (two statements, not one snapshot) |
| `UpsertRecurringJobAsync` | an update by key; when no row changed, an insert; when the insert meets SQLSTATE 23505 (a concurrent insert), the update again, and so on for at most three rounds (a row deleted and inserted by others in between), then `InvalidOperationException` |
| `TryAdvanceRecurringJobAsync(r, expected)` | one update of every column but `Id` `WHERE Id AND NextExecutionAt = expected`; true when one row changed |
| `GetRecurringJobAsync`, `GetAllRecurringJobsAsync` (by `Id`), `DeleteRecurringJobAsync` | one statement each |
| `AddHistoryEntryAsync`, `GetJobHistoryAsync` | one insert; one read by `JobId` ordered by `Id`, which is insertion order, as the file store returns it (callers pass timestamps taken before the write, so `Timestamp` is not the order). No per-job cap (the file store's `MaxHistoryEntriesPerJob` has no counterpart, as in the EF store) |
| `PurgeJobsAsync` | in batches of 1,000 ids read with the file store's purge predicate, ordered by `Id`: in one transaction, delete the jobs `WHERE Id = ANY(ids) AND <the predicate again>`, then the history rows of those ids whose job no longer exists. A job that left the predicate between the read and the delete keeps its row and its history. History whose job was removed by `DeleteJobAsync`, or written after its job was purged, is kept, as in both existing stores (nothing in the Jobs module calls `DeleteJobAsync`; the README gives the statement that removes such rows). A replayed batch deletes what is still there, and only the committed attempt's count is added. Returns the jobs deleted |
| `RequeueAbandonedJobsAsync(before)` | one read of at most 1,000 `Processing` rows whose `HeartbeatAt ?? StartedAt` is at or before `before` (by `Id`), then per row one update on its own `WHERE Id AND State = Processing AND ClaimId = <read> AND (HeartbeatAt ?? StartedAt) <= before` writing `Enqueued` and nulls to `StartedAt`, `ServerName`, `CancellationRequestedAt`, `ClaimId`, `HeartbeatAt`; a row renewed in between fails the predicate and is not re-enqueued. Returns the rows it changed, as stored. Rows beyond the bound wait for the next sweep. A failure midway: below |

**A failure midway through the per-row updates** of the scheduled transition or the requeue: when at least one row was
changed, the method stops, logs one Warning without values to `Jobs.Storage` and returns the rows changed so far, so
the caller writes their history entries; the rows not reached are found by the next pass. A row whose update failed
with an unknown outcome may have been changed and is then outside the result, with no history entry. When no row was
changed, the exception propagates. Cancellation, meaning the caller's token (a command timeout is a failure and
follows the rule above), is never swallowed: it propagates, and the rows already changed stay changed and have no
history entry, the loss the callers already have with the file store when their history write is cancelled.

### 3.6 Claiming a job

1. Read the oldest `Enqueued` job, the whole row (`CreatedAt`, then `Id`). None: return null.
2. `UPDATE … SET State = Processing, StartedAt = now, ServerName, ClaimId = <new 32-character GUID>,
   HeartbeatAt = now WHERE Id = id AND State = Enqueued AND RetryCount = <read>`. One row: return the candidate with
   those five values set on it, the times as stored (truncated, §3.3). No row: another worker took it; try the next
   candidate.
3. After a lost race the reads widen to the 8 oldest, tried in order; at most 4 such reads follow the first, so a
   call gives up after 33 lost races and returns null. Each lost race means another worker claimed a job, so a null
   under contention is not a stall: the worker polls again.

No second read follows the claim: a read that failed there would leave the job claimed by nobody until the sweep.
The returned copy is the stored row all the same. A writer that finds the job `Enqueued` changes its state (`JobClient`
deletes, cancels and requeues through `UpdateJobAsync` with a new state), which makes the claim lose. A job that left
`Enqueued` and came back between the read and the update came back through a shutdown, the sweep, a client requeue
or a retry; only the retry changes columns the claim does not write (`RetryCount`, `LastError`), and the
`RetryCount` condition makes the claim lose then.

A claim whose connection broke after the statement was sent is never retried blindly by the module (outcome
unknown), and the exception propagates. If the server applied it, the job is `Processing` under a claim nobody holds;
its heartbeat is never renewed and `RequeueAbandonedJobsAsync` re-enqueues it.

### 3.7 Errors

- A null argument throws `ArgumentNullException` before any I/O.
- A database failure propagates as the data module throws it (`DatabaseException` family, `DbUpdateException` for a
  failed insert); the store catches only the upsert's SQLSTATE 23505. `OperationCanceledException` is never wrapped.
- Retries are on for a store registered with `UseDatabaseStorage` unless the host's delegate turns them off (§3.1).
  The module then retries a read, an insert or a bulk statement whose failure is transient and whose outcome is
  known, and never one whose outcome is unknown, so a retried claim cannot claim twice. The store's two transactions
  run inside the execution strategy (§3.5).
- The Jobs server needs no change to survive an outage: on `auto/jobs-reliability` the worker, the scheduled poller,
  the recurring scheduler, the purge loop and the abandoned-job sweep each catch a storage exception, log it and wait
  one interval, and the claim renewal treats a failed renewal as a failure of that renewal only. A job whose outcome
  write fails stays `Processing` with no renewal, and the sweep re-enqueues it: the job runs again, the same
  at-least-once outcome the file store gives when its write fails. Two more behaviours of that server become likelier
  with a database and are not changed here: `JobWorker` writes a history entry after the claim and before the body,
  and when that write throws the job waits `Processing` for the sweep; `JobExecutor` reads the job before the body,
  and when that read throws it records the storage exception as the job's failure and consumes a retry for a body
  that never ran. Both are deferred rows of this epic's register for the improvement programme.
- The store's own log lines, to the `Jobs.Storage` logger when it has one: the tables were created (Information), a
  claim call gave up after its lost races (Debug, the count), characters were replaced (Debug, the count), a
  scheduled transition or a requeue stopped midway (Warning, the count changed). Its contexts log their commands as
  the data module does. A store built with the public constructor has no `Jobs.Storage` logger, so its midway stop
  shows only as the failed command its context logs at Error, and only when the host set `UseLogger` on the options;
  the constructor's doc comment and the README say so.
- No exception message or log line the store adds carries a job id, an argument, an error text or another value
  (gate 9).

### 3.8 Documentation

- A new `src/Darkraise/Jobs/Storage/Database/README.md` with the store's sample, held by a test between
  `// README:<name>` markers. Gate 8 asks for the section "in its folder's `README.md`" and names
  `src/Darkraise/Data/README.md` only for `src/Darkraise/Data/`; the Jobs module has no README today. The data
  module's README gains one line pointing to it. Beside the sample it states, in plain words: the READ COMMITTED
  requirement; that retries are on by default and what turning them off costs (one transient failure on an outcome
  write leaves the job `Processing` until the sweep, an hour by default, and runs it again); the fail-fast
  `EnsureCreatedAsync` call; the frozen shape and the hand-run `ALTER TABLE` rule; that the default table names equal
  `Darkraise.Jobs.EFCore`'s, that `EnsureCreatedAsync` refuses that store's tables, and that there is no migration
  from it (drain the old store, or give one of them a prefix or a
  schema); that heartbeats and sweep thresholds come from different machines' clocks, so `AbandonedJobTimeout` must
  stay well above their skew; the Jobs server's three hazards of §2 and §3.7; and the statement that removes history
  rows without a job.
- `CLAUDE.md`: the Jobs entry and pattern, the Data entry, the namespace list and the suite sizes.
- Notes on programme register rows 21, 23 and 26 (run the contract's rows on the provider), 27 (the frozen row
  shape) and 29 (`SKIP LOCKED` as a candidate).
- The doc comments of the Jobs module reworded in §2.

### 3.9 Testing

- **Contract** (`tests/Darkraise.Data.Testing/Jobs`): one case per existing test that decision 6's rule selects (a
  theory's rows are cases), with the same arrange and act and the same behaviour asserted, written against a store
  factory that also supplies the clock. An assert that depends on the file store's medium is restated, and the plan lists each: a comparison of
  `jobs.json`'s bytes (`Renew_returns_false_once_the_claim_is_gone`) becomes a comparison of the stored record, and
  two times one tick apart (`Fetch_sets_a_new_claim_and_heartbeat`) become two at least a microsecond apart. The
  database rows are entries of `BehaviourSuite.All`, so both hosts run them and `BehaviourSuiteTests` stays the only
  class with the `Category=Database` trait. The same cases run against `FileJobStorage` from one xUnit class in
  `tests/Darkraise.Tests/Data/Jobs`, without that trait and outside the NativeAOT app, on that assembly's
  `ManualClock` (`ManualClockGuardTests` allows it one `TimeProvider` subclass): they show that each restated case
  still describes the store the originals test, and they add nothing to the data floors. A database row isolates itself as every
  behaviour test does: it opens a `SchemaScope` (`tests/Darkraise.Data.Testing/Behaviour/Postgres/SchemaScope.cs`: a
  schema `drt_<16 hex digits>`, a source whose search path starts there, dropped with `CASCADE` on disposal), builds
  the store from `scope.Options<JobStorageContext>()` with `Schema` left null, and the tables land in the scope's
  schema. A row that sets `Schema` passes a second scope's schema name, so the schema already exists and its scope
  drops it. The one file-only fact of the two guarded classes
  (`A_file_written_before_the_claim_loads_and_requeues_by_StartedAt`) is on a named list with its reason: it asserts
  what is in a file. The facts of `FileJobStorageDurabilityTests` and the corruption facts of
  `jobs-reliability.acceptance.cs` are file-only too and are not on the list, because the guard reads neither file
  and an entry that names no fact it reads fails it (final review 2026-12-09). A second guard fails on a contract
  case that has no database row in `BehaviourSuite.All`. A guard test reads the fact names of the two file-store test files, and the one theory's name in
  `RecurringJobSchedulerTests`, and fails on a fact that is neither a contract case nor on that list, with a message
  that names both remedies; it fails as well on a contract case or a list entry whose fact no longer exists. The guard is how R32's "existing behaviour tests" stays true as those classes
  grow; a fact added there is a change of the storage contract, which the database store has to follow anyway.
- **Concurrency rows** (PostgreSQL): 16 concurrent fetchers over 4 stores and 200 jobs claim each job exactly once;
  a renewal racing a requeue ends in one of the two legal states; of two `TryAdvanceRecurringJobAsync` calls with the
  same expectation one returns true; two concurrent `FetchAndEnqueueDueScheduledJobsAsync` calls return each due job
  once between them, and two concurrent sweeps return each abandoned job once between them; an update under a stale
  state or claim changes nothing; a job that failed and was re-enqueued for a retry after a fetcher read it is not
  claimed from that read. An interleaving is forced without a production hook: a second connection holds a row lock
  so the store's statement waits, commits the competing change and releases; the upsert's three rounds use a
  `BEFORE INSERT` trigger in the test's schema that raises SQLSTATE 23505, and the midway failure a `BEFORE UPDATE`
  trigger on the jobs table that raises a non-transient SQLSTATE for one job id, with the store built with a logger
  so the Warning can be counted.
- **Golden SQL** (xUnit, no server): the module keys a statement's text by its shape and by which of its values are
  null, so a conditional write has several texts. Pinned: `UpdateJobAsync` with and without a claim, to `Processing`
  and to another state; the claim; `RenewClaimAsync`; the scheduled transition; `TryAdvanceRecurringJobAsync` with a
  null and a non-null expectation; the requeue with and without a claim; the purge's two deletes. Every text any
  contract or concurrency row produces is also checked structurally: a conditional write is a direct `UPDATE` or
  `DELETE`. That every value is a parameter follows from the store using no raw SQL: a guard fails when a type of the
  store's namespace references `FromSql`, `FromSqlRaw`, `SqlQuery`, `SqlQueryRaw`, `ExecuteSqlAsync` or
  `ExecuteSqlRawAsync`.
- **Model**: the `CREATE TABLE` texts for the default options and for a prefix with a schema; two stores with
  different prefixes in one process and one schema use their own tables; the layering guard; the row-and-record
  parity guard, a function over a record type, a row type and the list, tested on the three real pairs and on a
  fixture pair that has a missing property.
- **End to end**: a `JobServer` over the store on PostgreSQL runs an enqueued job to `Succeeded`, and two servers on
  one database run each of 50 jobs once, through `AddJobs().UseDatabaseStorage(...)`, in both hosts.
- **NativeAOT**: the data test app publishes with zero warnings and runs every row above that is a behaviour row; the
  data floors of both workflows (530 on Linux and 272 on Windows today; the server-less 13 stays) and the tools
  tests that pin them are raised. The `-p:DataDrivers=none` publish and its map check (`tools/data/map_check.py`) still pass: the
  store names no provider, and the contract's PostgreSQL rows sit behind `DATA_DRIVER_POSTGRES` as the other behaviour
  tests do.

### 3.10 Gates and delivery

Gates 1 to 3 always; 4 and 5 (programme paths); 6 (workflow files change with the floors); 8 (four new public types);
9 (no connection opened outside the module's rent; no value in a message; every value a parameter; nothing adapted
from EF Core or Hangfire). Gate 7 does not apply: no parser of server bytes changes. Commits are local; the branch is
pushed for CI once, at the end.

Delivery order: the plan's first task (§5); the model key variant; the model and schema creation; reads and inserts;
conditional writes and the claim; the contract and concurrency rows; registration and end to end; documentation.

## 4. Acceptance

A17 to A19 were rated medium in the draft and confirmed by the owner at the spec review (decisions 10 to 12).

A1. [test, high] Every contract case ported from `FileJobStorageTests` and `FileJobStorageClaimTests` passes against `DatabaseJobStorage` on PostgreSQL 14 and 18, in the xUnit host and in the NativeAOT app, and against `FileJobStorage` in the xUnit host.
A2. [test, neg, high] A fact added to either file-store test class with no contract case of its name, and absent from the file-only list, fails a guard test that names it.
A3. [test, high] Sixteen concurrent `FetchNextJobAsync` loops over four stores and 200 enqueued jobs return every job exactly once, each with `State` `Processing`, its own `ClaimId`, `HeartbeatAt` equal to `StartedAt`, and the given server name.
A4. [test, neg, high] `UpdateJobAsync` with a stale expected state, or with a record whose `ClaimId` differs from the stored one, returns false and changes no column of the row.
A5. [test, high] `UpdateJobAsync` with a record whose state is not `Processing` stores null `ClaimId` and `HeartbeatAt` and clears them on the record; with a record whose state is `Processing` it stores the later of the stored and the given heartbeat (a null on either side yielding the other) and writes the stored value onto the record, read in the update's own transaction.
A6. [test, high] `RenewClaimAsync` changes only `HeartbeatAt`, on the row and on the record, and returns false once the job is gone, is no longer `Processing`, or carries another claim.
A7. [test, high] `RequeueAbandonedJobsAsync` re-enqueues exactly the `Processing` jobs whose heartbeat, or start time when they have none, is at or before the threshold, clears their start time, server name, cancellation request and claim, and returns them as stored.
A8. [test, neg, high] A renewal that commits between the sweep's read and its write keeps the job `Processing` under its claim: the job is not in the sweep's result.
A9. [test, high] Of two `TryAdvanceRecurringJobAsync` calls that read the same `NextExecutionAt`, one returns true and stores its record, the other returns false and writes nothing; a call for a deleted recurring job returns false and creates no row.
A10. [test, high] Two concurrent `FetchAndEnqueueDueScheduledJobsAsync` calls return each due job once between them, and every returned job is `Enqueued` in the table.
A11. [test, high] `PurgeJobsAsync` deletes the jobs the file store's predicate names together with their history, returns their number, and keeps both the row and the history of a job that left the predicate before the delete.
A12. [test, high] The golden texts of the conditional writes listed in §3.9 (`UpdateJobAsync` in its four patterns, the claim, `RenewClaimAsync`, the scheduled transition, `TryAdvanceRecurringJobAsync` in its two, the requeue, the purge's two deletes) are each a direct `UPDATE` or `DELETE` with every value a parameter.
A13. [test, neg, high] No statement text the store produces during the contract and concurrency rows, whatever its pattern of null values, is a conditional write in the keyed form (`UPDATE … FROM (SELECT …)`), and no type of `Darkraise.Jobs.Storage.Database` references a raw SQL member of the data module (`FromSql`, `FromSqlRaw`, `SqlQuery`, `SqlQueryRaw`, `ExecuteSqlAsync`, `ExecuteSqlRawAsync`).
A14. [test, high] With `AutoCreateTables`, the first operation on a schema without the tables creates three tables with the columns, store types, keys and indexes of §3.3; with `TablePrefix = "app_"` and a `Schema` they are `app_Jobs`, `app_RecurringJobs` and `app_JobHistory` in that schema.
A15. [test, high] Two stores with different `TablePrefix` values in one process and one schema each create, read and write only their own tables; two with equal options share one built model.
A16. [test, neg, high] Without `AutoCreateTables` and without `EnsureCreatedAsync`, the store runs no DDL, and an operation on a database without the tables throws the module's exception.
A17. [test, confirmed] `AutoCreateTables` creates the tables on the store's first operation, not inside `UseDatabaseStorage`; concurrent first operations of one store run the check once.
A18. [test, confirmed] `FetchNextJobAsync` returns null after 33 lost races in one call even when jobs remain enqueued.
A19. [test, confirmed] A `LastError`, `LastErrorStackTrace` or history `Reason` holding U+0000 or a lone surrogate is stored with U+FFFD in its place.
A20. [test, high] A time written with `Kind` `Local` or `Unspecified` is stored as a UTC instant and read back with `Kind` `Utc`, truncated to the microsecond; a time compared in a predicate is truncated the same way, so a threshold equal to a stored time matches it.
A21. [test, high] A `LastError` of 100,000 characters round-trips through `UpdateJobAsync`.
A22. [test, high] `GetJobsByStateAsync` pages newest first with `Id` descending as the tie-break; `take <= 0` returns an empty list and sends no statement; `GetJobHistoryAsync` returns a job's entries in the order they were added, whatever their timestamps.
A23. [test, high] `CreateJobAsync` with an id that exists throws `DbUpdateException` and leaves the stored job unchanged; `UpsertRecurringJobAsync` called concurrently for one new id stores one row and throws nothing.
A24. [test, high] A `JobServer` built with `AddJobs().UseDatabaseStorage(db => db.UsePostgres(...), s => s.AutoCreateTables = true)` runs an enqueued job to `Succeeded` with its history, and two servers on one database run each of 50 jobs exactly once, in both hosts.
A25. [test, neg, high] No type of `Darkraise.Jobs` outside `Darkraise.Jobs.Storage.Database` references a `Darkraise.Data` namespace, and no type of `Darkraise.Data` references `Darkraise.Jobs`.
A26. [test, neg, high] A public or internal instance property of `JobRecord`, `RecurringJobRecord` or `JobHistoryEntry` with no counterpart on its row type, and not on the guard's list of unpersisted properties, fails a guard test that names it and states the frozen-shape rule; the guard's function fails the same way on a fixture pair with a missing property.
A27. [test, high] The NativeAOT publish of the data test app reports zero trim and AOT warnings, and its run and the xUnit `Category=Database` run have the same total and skipped counts.
A28. [test, neg, high] The existing golden SQL tests of epics 12 to 18 pass with no golden text edited: a context that does not override the model variant builds the model and the statements it built before.
A29. [test, neg, high] No exception message or log line added by the store holds a job id, an argument, an error text or a time.
A30. [test, high] The README sample for the store equals the test body between its markers, and each new public type carries doc comments in a folder where CS1591 is an error.
A31. [test, high] The two statements of a purge batch, and the update and read of an `UpdateJobAsync` whose record is `Processing`, run inside one transaction begun at READ COMMITTED (the context's log shows them between one `BEGIN` and its `COMMIT`); no other `IJobStorage` member begins a transaction, and none sends more than two statements inside one. Schema creation runs in the data module's own transaction and is outside this statement.
A32. [test, high] A store registered with `UseDatabaseStorage` in a container that has an `ISimpleLoggerFactory` writes "tables created" to the `Jobs.Storage` logger and its contexts' commands to the `Darkraise.Data.DbContext` logger; a `UseLogger` in the host's delegate replaces the latter.
A33. [test, neg, high] `UpsertRecurringJobAsync` whose row is deleted and inserted by others on each round throws after three rounds instead of returning with nothing stored.
A34. [test, high] A store registered with a delegate that names only the provider has retries on, and an outcome write (`UpdateJobAsync`) that fails once with a transient error succeeds; one whose delegate calls `EnableRetryOnFailure(0)` has none, and the same failure is thrown.
A35. [test, neg, high] Against three tables of the default names that lack the claim columns (the shape `Darkraise.Jobs.EFCore` creates), the store's `EnsureCreatedAsync` and its first operation under `AutoCreateTables` throw `InvalidOperationException` naming `TablePrefix` and `Schema`, and no row of those tables is changed or deleted.
A36. [test, neg, high] A job that was claimed, failed and re-enqueued for a retry after a fetcher read it as a candidate is not claimed from that read: the fetcher's update changes no row, and the job it finally returns carries the stored `RetryCount` and `LastError`.
A37. [test, high] When a per-row update of `FetchAndEnqueueDueScheduledJobsAsync` or `RequeueAbandonedJobsAsync` fails after at least one row was changed, the call returns the rows changed so far and logs one Warning without values; when an update fails before any row was changed, the exception is thrown; a call cancelled after at least one row was changed throws `OperationCanceledException` and the changed rows stay changed; two concurrent sweeps return each abandoned job once between them.

## 5. Riskiest assumption

That every statement of §3.5 and §3.6 translates to the **direct** form through the public LINQ API and publishes
with NativeAOT with zero warnings: a 21-column `ExecuteUpdateAsync` with a conditional set value, null set values for
nullable `DateTime`, enum and string columns, an equality with a nullable parameter that must match NULL, a
`HeartbeatAt ?? StartedAt` predicate, an array `Contains`, and a correlated `!Jobs.Any(...)` inside
`ExecuteDeleteAsync`; and that the model accepts internal entity types reached
only through `ModelBuilder.Entity<T>()` and `Set<T>()` on a context with no `DbSet` property (no rule refuses them:
the property scan tests the getter's accessibility, not the type's, `src/Darkraise/Data/Metadata/PropertyScanner.cs`,
and README §How entity types reach the module names `OnModelCreating` as a way in; the behaviour suite already saves
and queries the internal types `Hen` and `Egg`, `tests/Darkraise.Data.Testing/Behaviour/Postgres/Relationships.cs`).

Verified 2026-12-09 by the plan's first three tasks, on PostgreSQL 14.25 and 18.7
(`python3 tools/data/servers.py up postgres-14 postgres-18`):

- **The model** (Task 1, `4896348e5`): a context with no `DbSet` property maps the three internal row types through
  `ModelBuilder.Entity<T>()` and `Set<T>()` (`JobStorageModelTests`, 2 passed).
- **The direct form** (Task 2, `870fa5a32`): the nine conditional writes and five bounded reads are one LINQ statement
  each; their 14 golden texts are all in the direct form, none is refused and none writes a value as a literal
  (`JobStatementGoldenTests`). `UpdateJobAsync` writes 2 distinct texts over the server's 20 transitions (a claim that
  is null is `IS NULL`; every other null value is a parameter), far below the cache of 1,024 texts per model.
- **The servers** (Task 3, `JobStatementProbes`):
  `DARKRAISE_DATA_SERVERS=<file> DARKRAISE_DATA_TESTS=Jobs_statements_change_the_rows_their_predicates_name,Jobs_bounded_reads_use_their_indexes,Jobs_transactions_take_at_most_two_savepoints tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
  passed its 7 rows (three on each server and the server-less one). Every write changes the row its predicate names
  and returns 1, and returns 0 and changes nothing for the row beside it; the later heartbeat holds in its five
  combinations of stored and given values.
- **The plans**, the same on both servers, on 10,000 jobs after `ANALYZE`, none with a sequential scan: the claim
  read is an index scan of `IX_Jobs_State_CreatedAt_Id` with no sort; the due read a bitmap scan of
  `IX_Jobs_State_ScheduledAt` and the retry read one of `IX_Jobs_State_NextRetryAt`, each followed by a sort on the
  time `NULLS FIRST`, then `Id`; the abandoned read a bitmap scan on `State` alone (the planner took
  `IX_Jobs_State_NextRetryAt`), a filter and a sort on `Id`; the purge read a `BitmapOr` of three scans of
  `IX_Jobs_State_CompletedAt` and one on `State` for `Deleted`, then a sort on `Id`. The index set of §3.3 is
  unchanged.
- **The savepoints**: the context's log carries each one as the first statement of its bulk statement's batch
  (`SAVEPOINT darkraise_save_1; DELETE …`). The purge transaction takes 2 and the transaction of `UpdateJobAsync` to
  `Processing` with a read by key takes 1; the read takes none.
- **NativeAOT**: `dotnet publish tests/Darkraise.Data.AotTests/Darkraise.Data.AotTests.csproj -c Release -r linux-x64`
  ended with no warning, and `darkraise-data-tests` against both servers ended `536 passed, 0 failed, 0 skipped`, the
  three rows passing on each.

No statement fell to the keyed form or was refused, so nothing was redesigned.

Evidence for the part that does not need code: the single-winner property of step 2 of §3.6 rests on PostgreSQL's
READ COMMITTED rule that an `UPDATE` which waited re-evaluates its `WHERE` on the updated row
(https://www.postgresql.org/docs/current/transaction-iso.html#XACT-READ-COMMITTED), and on the module writing a plain
filter as a direct statement (`src/Darkraise/Data/README.md` §Bulk updates and deletes, "Two forms"); conditional and
coalesce expressions translate (`src/Darkraise/Data/Query/ExpressionTranslator.cs`, `Conditional` and `Coalesce`).

## 6. Prerequisite

`master` must hold `auto/jobs-reliability` before the plan is written (decision 3). Met on 2026-12-09 (decision 16):
`master` holds it at `98775d492` and this branch merged `master` at `1102ba597` (gate 1).

## 7. Checked against the code (2026-12-08)

What the draft left unverified, and what the code says. Each result is applied in the section named.

- **Test isolation.** `SchemaScope` gives a behaviour test its own schema and a source whose search path starts
  there; `oracle.Scope.Schema` is that schema's name. Applied in §3.9.
- **The documentation guard.** `PngApngQaAcceptanceTests` A27 diffs `src/Darkraise` against a fixed base commit and
  requires, for each file with an added public declaration, an `.editorconfig` at or above it that makes CS1591 an
  error, and a doc comment on each added public line. No folder list exists. Applied in §3.2.
- **U+0000.** The driver refuses it in a string parameter before sending (`TextCodec`), so the write fails with
  `ArgumentException`, not a server error. Applied in §3.3 and A19.
- **Transactions under retries.** With `EnableRetryOnFailure`, a transaction begins only inside
  `CreateExecutionStrategy().ExecuteAsync`, with the context created inside the delegate. Applied in §3.5 and §3.7.
- **The Jobs server under a storage failure.** Every loop of `auto/jobs-reliability`'s server catches, logs and
  waits; a failed outcome write leaves the job to the sweep. Applied in §3.7. One hazard in that branch is outside
  this epic and is reported to the owner: `RecurringJobScheduler` advances a recurring job
  (`TryAdvanceRecurringJobAsync`) and then creates the job (`CreateJobAsync`) as two calls, so a storage failure
  between them loses that occurrence. A database makes that window more likely to be hit than a local file does.
  Fable's review found two more of the same kind, described in §3.7: the worker's history write between the claim
  and the body, and the executor's read before the body, whose failure is recorded as the job's own. All three are
  deferred rows 5 to 7 of this epic's register.
- **Schema creation.** `EnsureCreatedAsync` tests only the model's tables, creates a named schema, takes an advisory
  lock and throws on a partial set. Applied in §3.1.
- **The EF Core store's names.** `Darkraise.Jobs.EFCore` names its tables `<prefix>Jobs`, `<prefix>RecurringJobs`
  and `<prefix>JobHistory` with an empty default prefix, as §2 says. A store pointed at those tables finds all three,
  creates nothing and refuses them: `EnsureCreatedAsync` and the first operation of every store, with or without
  `AutoCreateTables`, read the claim columns once by key and throw `InvalidOperationException` when they are missing
  (final review 2026-12-09: without that read a default-options store advanced the other store's recurring jobs and
  purged its finished jobs, whose statements name only columns both shapes have).
- **CI.** `portable-tests.yml` runs Linux (`ubuntu-24.04`, every push to `feat/**`) and macOS (`macos-latest`, by
  dispatch); `ci.yml` runs Windows (`windows-latest`, by dispatch) and declares `workflow_dispatch`; `publish.yml`
  gates `master` and tags. This host is Linux, so Windows Git Bash and macOS are uncovered here. The epic adds no
  shell script; what it changes for those platforms is test code and the Windows data floors. The early-CI question
  is asked at the spec review.

## Critic findings

The architecture critic (`dforge:judge-opus`, 2026-12-08; report
`.dforge/critic-2026-12-08-data-job-storage-design-report.md`): no Blocker, 2 High (1 fixed, 1 answered), 10 Medium
and 5 Nit, applied except where a line says otherwise.

- **High, fixed: the frozen shape and the parity guard met with no legal move.** §2 now states the rule for a change
  of shape before migrations (a breaking change with hand-run `ALTER TABLE` text), §3.3 gives the guard a reasoned
  list of unpersisted properties and a message naming the rule (A33), and the index set is completed in the same
  pass. No shape marker is written, with the reason in §2.
- **High, answered: §1 promised that a recurring occurrence fires once.** §1 now says what the design delivers: one
  server advances an occurrence, and the occurrence is lost when the store fails between the scheduler's advance and
  its insert. The design stands without the scheduler fix because that code is the Jobs server's, unchanged by every
  store and owned by the improvement programme; the fix is a deferred row of this epic's register and the README
  states the behaviour. Whether it should instead be a prerequisite of this epic is put to the spec review.
- Medium, applied: the claim's second read is dropped (§3.6).
- Medium, applied after Fable's ruling: a store registered with `UseDatabaseStorage` has retries on, and the host's
  `EnableRetryOnFailure(0)` turns them off (§3.1, A34). The first answer, that a default could not be undone, was
  wrong on the code.
- Medium, applied: the store is registered through a factory and gets the two loggers (§3.1, §3.7, A32).
- Medium, applied: the golden texts are named per pattern, the rest checked structurally, and the first task counts
  the texts (§3.9, A12, A13, §5).
- Medium, applied in part: `Jobs (State, CompletedAt)` is added; history rows without a job are kept, as in both
  existing stores, with the reason and the remedy (§3.5, §3.8).
- Medium, applied in part: the default table names stay `Jobs`, `RecurringJobs` and `JobHistory`, so `TablePrefix`
  means what it means on the EF Core store. After Fable's ruling the store checks the claim columns when it finds
  the tables already there and refuses another store's tables (§3.1, A35); since the final review a store without
  `AutoCreateTables` makes the same read before its first operation.
- Medium, applied in part: the file-store rows run in the xUnit host only and leave the NativeAOT floors; the
  originals and the name guard stay, with the reason, and the restated asserts are named (decision 6, §3.9, A1).
- Medium, applied in part: READ COMMITTED is a stated requirement and the store's transactions begin at it (§3.1,
  A31). SQLSTATE 40001 is not turned into a lost race: that would add a catch to four methods for a configuration
  the store documents as unsupported.
- Medium, applied: the scheduled transition and the requeue read a bounded batch and, on a failure midway, return
  the rows changed so far (§3.5, A37). The first answer, one transaction of up to 1,000 per-row updates, was
  withdrawn on Fable's High finding.
- Medium, applied: A17 carries the start-up trade, the fail-fast path is documented and first use is gated (§3.1).
- Nit, applied: the upsert is bounded at three rounds (A33).
- Nit, applied on Fable's ruling too: a claim call reads one row first and widens to eight only after a lost race
  (§3.6).
- Nit, applied: `GetJobsByStateAsync` breaks ties by `Id` descending and `GetJobHistoryAsync` orders by `Id` (A22).
- Nit, applied: the clock-skew sentence (§3.8).
- Nit, applied: the three comments that name the file store as the only store with claims are reworded (§2).
- Nit, not applied: every claim call keeps trying the candidates oldest first. A random start would hand a lone
  worker its jobs out of order, which the contract's oldest-first facts assert.

## Review rulings

Fable's spec review, round 1 (`dforge:judge-fable`, 2026-12-08; report
`.dforge/spec-review-2026-12-08-data-job-storage-design-1-report.md`): 25 rulings, nothing undecided, one High of
its own left open, fixed here. Its nine Medium and nine Nit findings are applied. Round 2
(`.dforge/spec-review-2026-12-08-data-job-storage-design-2-report.md`) checked only that fix: 3 rulings, nothing
undecided, no Blocker or High open; its wording corrections are applied.

- Owner decision 3 — delivered by §3.5, §3.6, §6 and A3 to A10.
- Owner decision 4 — delivered by §3.5, §3.6, A3, A12 and A13; no raw SQL, no tracked save.
- Owner decision 5 — delivered; "not taken over" lacked an acceptance statement, now A35.
- Register row 1 — delivered once the contract takes in the storage theory outside the two classes (decision 6).
- Register rows 2 and 3 — delivered.
- Register row 4 — delivered with A35.
- Author's choice 6 — stands, with the selecting rule stated and the `TryAdvance` theory added.
- Author's choice 7 — stands.
- Author's choice 8 — stands; no guard rule forbids the Jobs module an internal member of the data module.
- Author's choice 9 — stands; only the direct form re-checks its predicate.
- Critic High 1 — the fix is sufficient; no shape marker is acceptable; A26 reworded to match.
- Critic High 2 — the answer holds; the scheduler fix is not a prerequisite of this epic and no question goes to
  the owner; register row 5 now says the fix needs a create-if-absent member on `IJobStorage`.
- Retries — overruled: `UseDatabaseStorage` turns retries on before the host's delegate, and the changed default is
  shown at the owner's review.
- Default table names — stand; the refusal of a check does not, and the store now checks the claim columns.
- SQLSTATE 40001 — stands as not handled; §3.1 says what retries do with it.
- History rows without a job — kept.
- The originals and the name guard — stay; the guard also fails on an entry whose fact is gone.
- The claim without a second read — sound; the stale-copy gap is closed with the `RetryCount` condition (A36).
- One transaction of up to 1,000 per-row updates — not sound (the High finding): withdrawn, per-row statements on
  their own with a defined midway failure (§3.5, A37).
- Registration through a factory — sound; when the delegates run and what the registration replaces are stated.
- Golden texts per null pattern — sound; A13's literal clause replaced by the no-raw-SQL guard.
- Internal consistency — the listed mismatches are corrected (A26, the 40001 sentence, A31, the depth wording,
  "every column but `Id`").
- Acceptance checkability — every statement can be a test; how an interleaving is forced is stated in §3.9, and
  A28 is the existing golden tests passing unedited.
- Riskiest assumption — the right one and acceptable as the plan's first task, with the plan checks and the
  savepoint count added.
- A17, A18, A19 — recommendations only, for the owner: keep creation on first use; keep the bounded give-up;
  replace the character, lone surrogates included.
- Fable's own findings applied beyond the above: lone surrogates (§3.3); the heartbeat read-back in one transaction
  (§3.5, A31); the Jobs server's two further hazards described and deferred (§3.7, register rows 6 and 7); the
  index set confirmed by plans before the freeze (§3.3, §5); the first-use gate's three cases and the options'
  null and empty values (§3.1).
- Round 2, the High finding — answered: the store's two transactions take two savepoints and one, the per-row
  updates take none, no row lock spans a round trip and no deadlock between them is possible.
- Round 2, the fix — introduces no Blocker or High: the midway-failure rule and the two-statement transaction of
  `UpdateJobAsync` to `Processing` are sound.
- Round 2, A31 and A37 — checkable and consistent with §3.5, once A31 is scoped to `IJobStorage` members and §3.9
  names the trigger that forces A37's failure.
